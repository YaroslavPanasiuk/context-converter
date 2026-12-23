using ContextConverter.Core;

namespace ContextConverter.Tests;

public sealed class JobQueueTests : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private readonly TempFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private sealed class FakeConverter(Func<string, CancellationToken, Task<ConversionResult>> convert) : IConverter
    {
        public bool Handles(ActionId id) => true;
        public Task<ConversionResult> ConvertAsync(string input, ActionId id, IProgress<double> progress, CancellationToken ct) =>
            convert(input, ct);
    }

    private static JobQueue Queue(int parallelism, Func<string, CancellationToken, Task<ConversionResult>> convert) =>
        new([new FakeConverter(convert)], parallelism);

    private string NewFile(string name)
    {
        File.WriteAllText(_folder.File(name), "x");
        return _folder.File(name);
    }

    private static Task<ConversionResult> Ok(string input) => Task.FromResult(new ConversionResult(input + ".out", []));

    [Fact]
    public async Task One_failure_does_not_stop_the_others()
    {
        var queue = Queue(1, (input, _) => input.EndsWith("2.png") ? throw new ConversionException("Nope.") : Ok(input));
        var jobs = Enumerable.Range(1, 3).Select(i => queue.Add(NewFile($"{i}.png"), ActionId.ToJpg)).ToList();
        await queue.WhenIdleAsync().WaitAsync(Limit);
        Assert.Equal([JobState.Done, JobState.Failed, JobState.Done], jobs.Select(j => j.State));
        Assert.Equal("Nope.", jobs[1].Message);
        Assert.Equal(jobs[0].Input + ".out", jobs[0].OutputPath);
    }

    [Fact]
    public async Task Never_runs_more_than_allowed_at_once()
    {
        int running = 0, most = 0;
        var gate = new Lock();
        var queue = Queue(3, async (input, _) =>
        {
            lock (gate) most = Math.Max(most, ++running);
            await Task.Delay(15);
            lock (gate) running--;
            return await Ok(input);
        });
        for (var i = 0; i < 20; i++) queue.Add(NewFile($"{i}.png"), ActionId.ToJpg);
        await queue.WhenIdleAsync().WaitAsync(Limit);
        Assert.Equal(3, most);
    }

    private sealed class OneAtATime(TaskCompletionSource release) : IConverter
    {
        private int _running;
        public int Most { get; private set; }
        public int MaxParallel => 1;
        public bool Handles(ActionId id) => ConversionActions.IsVideo(id);
        public async Task<ConversionResult> ConvertAsync(string input, ActionId id, IProgress<double> progress, CancellationToken ct)
        {
            Most = Math.Max(Most, Interlocked.Increment(ref _running));
            await release.Task;
            Interlocked.Decrement(ref _running);
            return new(input, []);
        }
    }

    [Fact]
    public async Task Videos_run_one_at_a_time_without_holding_up_images()
    {
        var release = new TaskCompletionSource();
        var video = new OneAtATime(release);
        var queue = new JobQueue([video, new FakeConverter((input, _) => Ok(input))], 3);
        for (var i = 0; i < 4; i++) queue.Add(NewFile($"{i}.mp4"), ActionId.ToH264);
        var image = queue.Add(NewFile("photo.png"), ActionId.ToJpg);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!image.IsFinished && clock.Elapsed < Limit) await Task.Delay(5);
        Assert.Equal(JobState.Done, image.State); // finished while the first video was still going

        release.SetResult();
        await queue.WhenIdleAsync().WaitAsync(Limit);
        Assert.Equal(1, video.Most);
    }

    [Fact]
    public async Task Cancel_stops_running_and_waiting_jobs_and_later_jobs_still_run()
    {
        var started = new TaskCompletionSource();
        var block = true;
        var queue = Queue(1, async (input, ct) =>
        {
            started.TrySetResult();
            if (block) await Task.Delay(Timeout.Infinite, ct);
            return await Ok(input);
        });
        var running = queue.Add(NewFile("1.png"), ActionId.ToJpg);
        var waiting = queue.Add(NewFile("2.png"), ActionId.ToJpg);
        await started.Task.WaitAsync(Limit);

        queue.CancelAll();
        await queue.WhenIdleAsync().WaitAsync(Limit);
        Assert.Equal((JobState.Cancelled, JobState.Cancelled), (running.State, waiting.State));

        block = false;
        var later = queue.Add(NewFile("3.png"), ActionId.ToJpg);
        await queue.WhenIdleAsync().WaitAsync(Limit);
        Assert.Equal(JobState.Done, later.State);
    }

    [Theory]
    [InlineData("notes.txt", "This file type doesn't work with this action.")]
    [InlineData("photo.jpg", "This file is already in that format.")]
    [InlineData("clip.mp4", "This file type doesn't work with this action.")]
    public async Task Files_that_do_not_fit_are_skipped(string name, string message)
    {
        var queue = Queue(1, (_, _) => throw new InvalidOperationException("must not run"));
        var job = queue.Add(NewFile(name), ActionId.ToJpg);
        await queue.WhenIdleAsync().WaitAsync(Limit);
        Assert.Equal((JobState.Skipped, message), (job.State, job.Message));
    }

    [Fact]
    public async Task A_missing_file_says_so()
    {
        var queue = Queue(1, (input, _) => Ok(input));
        var job = queue.Add(_folder.File("gone.png"), ActionId.ToJpg);
        await queue.WhenIdleAsync().WaitAsync(Limit);
        Assert.Equal((JobState.Failed, "This file no longer exists."), (job.State, job.Message));
    }

    [Fact]
    public async Task Unexpected_errors_stay_plain_but_are_logged()
    {
        var logged = new List<string>();
        var queue = new JobQueue([new FakeConverter((_, _) => throw new InvalidOperationException("secret detail"))], 1, logged.Add);
        var job = queue.Add(NewFile("1.png"), ActionId.ToJpg);
        await queue.WhenIdleAsync().WaitAsync(Limit);
        Assert.Equal((JobState.Failed, "Something went wrong with this file."), (job.State, job.Message));
        Assert.Contains("secret detail", Assert.Single(logged));
    }

    [Fact]
    public async Task An_observer_sees_every_job_once_even_those_added_before_it()
    {
        var queue = Queue(2, (input, _) => Ok(input));
        var seen = new List<Job>();
        var early = queue.Add(NewFile("1.png"), ActionId.ToJpg);
        queue.Observe(seen.Add);
        var late = queue.Add(NewFile("2.png"), ActionId.ToJpg);
        await queue.WhenIdleAsync().WaitAsync(Limit);
        Assert.Equal([early, late], seen);
    }

    [Fact]
    public async Task Notes_and_skips_from_a_converter_reach_the_job()
    {
        var queue = Queue(1, (input, _) => Task.FromResult(input.EndsWith("1.png")
            ? new ConversionResult(input, ["Only the first page was kept."])
            : new ConversionResult(null, ["This image is already 16:9."], Skipped: true)));
        var noted = queue.Add(NewFile("1.png"), ActionId.ToJpg);
        var skipped = queue.Add(NewFile("2.png"), ActionId.FitOriginal);
        await queue.WhenIdleAsync().WaitAsync(Limit);
        Assert.Equal((JobState.Done, "Only the first page was kept."), (noted.State, noted.Message));
        Assert.Equal((JobState.Skipped, "This image is already 16:9."), (skipped.State, skipped.Message));
    }
}
