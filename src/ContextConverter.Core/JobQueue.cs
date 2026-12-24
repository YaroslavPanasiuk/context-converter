using System.Diagnostics;

namespace ContextConverter.Core;

public enum JobState { Waiting, Running, Done, Skipped, Failed, Cancelled }

/// <summary>What to do with one file, or with several that make one result. Properties change on background threads.</summary>
public sealed class Job(IReadOnlyList<string> inputs, ActionId action)
{
    public string Input { get; } = inputs[0];

    /// <summary>All the files. Grows until the whole selection has arrived.</summary>
    public IReadOnlyList<string> Inputs { get; private set; } = inputs;
    public ActionId Action { get; } = action;
    public JobState State { get; private set; } = JobState.Waiting;
    public double Progress { get; private set; }
    public string? Message { get; private set; }
    public string? OutputPath { get; private set; }

    public bool IsFinished => State is not (JobState.Waiting or JobState.Running);

    public event Action? Changed;

    internal CancellationTokenSource Cancellation { get; } = new();

    internal void Include(string another)
    {
        Inputs = [.. Inputs, another];
        Changed?.Invoke();
    }

    internal void Report(double progress)
    {
        Progress = progress;
        Changed?.Invoke();
    }

    internal void Set(JobState state, string? message = null, string? outputPath = null)
    {
        (Message, OutputPath, State) = (message, outputPath, state);
        Changed?.Invoke();
    }
}

/// <summary>Runs jobs in the order they were added, a few at a time.</summary>
/// <param name="settle">How long no file must arrive before a selection counts as complete.</param>
/// <param name="moreFilesComing">Whether other copies of the app are still about to hand over a file.</param>
public sealed class JobQueue(IReadOnlyList<IConverter> converters, int parallelism, Action<string>? log = null,
    TimeSpan? settle = null, Func<bool>? moreFilesComing = null)
{
    private static readonly TimeSpan LongestWaitForMore = TimeSpan.FromSeconds(15);
    private readonly TimeSpan _settle = settle ?? TimeSpan.FromSeconds(1.5);
    private Job? _collecting;
    private long _lastArrival;

    private readonly Lock _gate = new();
    private readonly List<Job> _waiting = [];
    private readonly List<IConverter> _busy = []; // one entry per running job
    private readonly HashSet<Job> _unfinished = [];
    private readonly List<Job> _all = [];
    private TaskCompletionSource _idle = Completed();
    private Action<Job>? _observer;
    private int _running;

    /// <summary>
    /// Reports every job once, in order, including those added before this call: files can arrive before the
    /// window exists. The observer runs inside the queue's lock, so it must be quick and not call back.
    /// </summary>
    public void Observe(Action<Job> observer)
    {
        lock (_gate)
        {
            _all.ForEach(observer);
            _observer += observer;
        }
    }

    public bool IsIdle { get { lock (_gate) return _unfinished.Count == 0; } }

    public void Add(Selection selection)
    {
        if (selection.Files.Count == 0) return;
        if (selection is { IsWhole: true, Action: ActionId.Combine }) Add(new Job(selection.Files, selection.Action), collect: false);
        else foreach (var file in selection.Files) Add(file, selection.Action);
    }

    public Job Add(string input, ActionId action) => Add(new Job([input], action), collect: action == ActionId.Combine);

    private Job Add(Job job, bool collect)
    {
        lock (_gate)
        {
            if (collect)
            {
                _lastArrival = Stopwatch.GetTimestamp();
                if (_collecting is { } open)
                {
                    open.Include(job.Input);
                    return open;
                }
                _collecting = job;
            }
            if (_unfinished.Count == 0) _idle = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _unfinished.Add(job);
            _all.Add(job);
            _observer?.Invoke(job);
            if (!collect) _waiting.Add(job);
        }
        if (collect) _ = Task.Run(() => CollectAsync(job));
        else StartNext();
        return job;
    }

    /// <summary>Explorer hands over a selection one file at a time without saying how many there are.</summary>
    private async Task CollectAsync(Job job)
    {
        while (true)
        {
            await Task.Delay(50);
            var more = moreFilesComing?.Invoke() == true;
            lock (_gate)
            {
                var quiet = Stopwatch.GetElapsedTime(_lastArrival);
                var complete = quiet >= _settle && (!more || quiet >= LongestWaitForMore);
                if (!complete && !job.Cancellation.IsCancellationRequested) continue;
                _collecting = null; // the next file starts a new job
                _waiting.Add(job);
                break;
            }
        }
        StartNext();
    }

    public void CancelAll()
    {
        List<Job> jobs;
        lock (_gate) jobs = [.. _unfinished];
        foreach (var job in jobs) job.Cancellation.Cancel();
    }

    public Task WhenIdleAsync() { lock (_gate) return _idle.Task; }

    private void StartNext()
    {
        while (true)
        {
            Job job;
            lock (_gate)
            {
                if (_running >= parallelism) return;
                // The first job whose converter has room, so a long video doesn't hold up images behind it.
                var next = _waiting.FindIndex(j => ConverterFor(j) is not { } c || _busy.Count(b => b == c) < c.MaxParallel);
                if (next < 0) return;
                job = _waiting[next];
                _waiting.RemoveAt(next);
                _running++;
                if (ConverterFor(job) is { } converter) _busy.Add(converter);
            }
            _ = Task.Run(() => RunAsync(job));
        }
    }

    private IConverter? ConverterFor(Job job) => converters.FirstOrDefault(c => c.Handles(job.Action));

    private async Task RunAsync(Job job)
    {
        try { await ConvertAsync(job); }
        catch (OperationCanceledException) when (job.Cancellation.IsCancellationRequested) { job.Set(JobState.Cancelled); }
        catch (ConversionException e)
        {
            log?.Invoke($"{job.Action} {job.Input}: {e.Message} {e.InnerException}");
            job.Set(JobState.Failed, e.Message);
        }
        catch (Exception e)
        {
            log?.Invoke($"{job.Action} {job.Input}: {e}");
            job.Set(JobState.Failed, "Something went wrong with this file.");
        }
        finally
        {
            lock (_gate)
            {
                _running--;
                if (ConverterFor(job) is { } converter) _busy.Remove(converter);
                _unfinished.Remove(job);
                if (_unfinished.Count == 0) _idle.TrySetResult();
            }
            StartNext();
        }
    }

    private async Task ConvertAsync(Job job)
    {
        var ct = job.Cancellation.Token;
        ct.ThrowIfCancellationRequested();

        if (job.Action == ActionId.Combine)
        {
            await RunConverterAsync(job, ct); // it checks each file itself
            return;
        }
        var extension = Path.GetExtension(job.Input);
        if (!Path.IsPathFullyQualified(job.Input))
            throw new ConversionException("This file isn't in a normal folder. Copy it to this PC first.");
        if (!ConversionActions.For(extension).Contains(job.Action))
        {
            job.Set(JobState.Skipped, ConversionActions.IsOwnFormat(extension, job.Action)
                ? "This file is already in that format."
                : "This file type doesn't work with this action.");
            return;
        }
        if (!File.Exists(job.Input)) throw new ConversionException("This file no longer exists.");
        await RunConverterAsync(job, ct);
    }

    private async Task RunConverterAsync(Job job, CancellationToken ct)
    {
        job.Set(JobState.Running);
        var result = await ConverterFor(job)!.ConvertAllAsync(job.Inputs, job.Action, new DirectProgress(job.Report), ct);
        job.Set(result.Skipped ? JobState.Skipped : JobState.Done,
            result.Notes.Count == 0 ? null : string.Join(" ", result.Notes), result.OutputPath);
    }

    private static TaskCompletionSource Completed()
    {
        var source = new TaskCompletionSource();
        source.SetResult();
        return source;
    }

    /// <summary>Unlike Progress&lt;T&gt;, reports in order and before the job finishes.</summary>
    private sealed class DirectProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
