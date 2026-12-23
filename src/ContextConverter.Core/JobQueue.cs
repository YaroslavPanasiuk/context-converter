namespace ContextConverter.Core;

public enum JobState { Waiting, Running, Done, Skipped, Failed, Cancelled }

/// <summary>One file and what to do with it. Properties change on background threads.</summary>
public sealed class Job(string input, ActionId action)
{
    public string Input { get; } = input;
    public ActionId Action { get; } = action;
    public JobState State { get; private set; } = JobState.Waiting;
    public double Progress { get; private set; }
    public string? Message { get; private set; }
    public string? OutputPath { get; private set; }

    public bool IsFinished => State is not (JobState.Waiting or JobState.Running);

    public event Action? Changed;

    internal CancellationTokenSource Cancellation { get; } = new();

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
public sealed class JobQueue(IReadOnlyList<IConverter> converters, int parallelism, Action<string>? log = null)
{
    private readonly Lock _gate = new();
    private readonly Queue<Job> _waiting = [];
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

    public Job Add(string input, ActionId action)
    {
        var job = new Job(input, action);
        lock (_gate)
        {
            if (_unfinished.Count == 0) _idle = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _unfinished.Add(job);
            _all.Add(job);
            _observer?.Invoke(job);
            _waiting.Enqueue(job);
        }
        StartNext();
        return job;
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
                if (_running >= parallelism || !_waiting.TryDequeue(out job!)) return;
                _running++;
            }
            _ = Task.Run(() => RunAsync(job));
        }
    }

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

        var offered = ConversionActions.For(Path.GetExtension(job.Input));
        if (!offered.Contains(job.Action))
        {
            job.Set(JobState.Skipped, offered.Count == 0
                ? "This file type doesn't work with this action."
                : "This file is already in that format.");
            return;
        }
        if (!File.Exists(job.Input)) throw new ConversionException("This file no longer exists.");

        job.Set(JobState.Running);
        var converter = converters.First(c => c.Handles(job.Action));
        var result = await converter.ConvertAsync(job.Input, job.Action, new DirectProgress(job.Report), ct);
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
