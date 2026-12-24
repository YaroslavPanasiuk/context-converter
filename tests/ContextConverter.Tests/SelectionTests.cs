using System.Text;
using ContextConverter.Core;

namespace ContextConverter.Tests;

public sealed class SelectionTests
{
    public static IReadOnlyList<string> ManyFiles { get; } =
        [.. Enumerable.Range(0, 1000).Select(i => $@"C:\Мої фото & 100%\{new string('ї', 220)} {i:0000}.png")];

    private static IReadOnlyList<string> Read(string text) => Selection.ReadFiles(new MemoryStream(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void Reads_a_thousand_long_paths_in_order() =>
        Assert.Equal(ManyFiles, Read(string.Concat(ManyFiles.Select(f => f + "\0"))));

    [Theory]
    [InlineData("")]
    [InlineData("\0")]
    [InlineData(@"C:\cut off.pn")]
    public void Input_without_a_complete_path_gives_nothing(string text) => Assert.Empty(Read(text));

    [Fact]
    public void A_path_that_was_cut_off_is_ignored() => Assert.Equal([@"C:\a.png"], Read("C:\\a.png\0C:\\b.p"));

    [Fact]
    public async Task A_whole_selection_to_combine_is_one_job_that_starts_at_once()
    {
        var queue = new JobQueue([], 2, settle: TimeSpan.FromMinutes(1), moreFilesComing: () => true);
        var jobs = new List<Job>();
        queue.Observe(jobs.Add);
        queue.Add(new Selection(ActionId.Combine, ManyFiles, IsWhole: true));
        Assert.Equal(ManyFiles, Assert.Single(jobs).Inputs);
        await queue.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(10)); // far less than the wait for more files
    }

    [Fact]
    public void Other_actions_get_one_job_per_file_in_order()
    {
        var queue = new JobQueue([], 2);
        var jobs = new List<Job>();
        queue.Observe(jobs.Add);
        queue.Add(new Selection(ActionId.ToJpg, ManyFiles, IsWhole: true));
        Assert.Equal(ManyFiles, jobs.Select(j => j.Input));
    }

    [Fact]
    public async Task A_file_without_a_normal_path_is_explained()
    {
        var queue = new JobQueue([], 1);
        var job = queue.Add(@"Phone\DCIM\photo.png", ActionId.ToJpg);
        await queue.WhenIdleAsync();
        Assert.Equal((JobState.Failed, "This file isn't in a normal folder. Copy it to this PC first."), (job.State, job.Message));
    }

    [Fact]
    public void The_store_version_keeps_its_data_in_its_own_package()
    {
        Assert.Equal(@"C:\L\ContextConverter", AppFolders.DataFor(null, @"C:\L"));
        Assert.Equal(@"C:\L\Packages\Some.App_abc\LocalState", AppFolders.DataFor("Some.App_abc", @"C:\L"));
        Assert.False(AppFolders.IsPackaged);
    }
}
