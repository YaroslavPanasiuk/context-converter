using System.Collections.Concurrent;
using ContextConverter.Core;
using ContextConverter.Core.Shell;

namespace ContextConverter.Tests;

public class InstanceChannelTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private readonly string _name = "cc-test-" + Guid.NewGuid().ToString("N");

    [Fact]
    public void Only_one_owner_at_a_time()
    {
        var first = InstanceChannel.TryBecomeOwner(_name, _ => { });
        Assert.NotNull(first);
        Assert.Null(InstanceChannel.TryBecomeOwner(_name, _ => { }));
        first.Dispose();
        using var next = InstanceChannel.TryBecomeOwner(_name, _ => { });
        Assert.NotNull(next);
    }

    [Fact]
    public async Task Many_files_sent_at_once_all_arrive_intact()
    {
        var received = new ConcurrentBag<Selection>();
        using var owner = InstanceChannel.TryBecomeOwner(_name, received.Add);
        var paths = Enumerable.Range(0, 50).Select(i => $@"C:\Мої фото & 100%\їжак {i}.png").ToList();
        var sent = await Task.WhenAll(paths.Select(p =>
            Task.Factory.StartNew(() => InstanceChannel.Send(_name, new Selection(ActionId.Fit4K, [p], IsWhole: false), Limit), TaskCreationOptions.LongRunning)));
        Assert.All(sent, Assert.True);
        // Send returns only after the owner has the file, so nothing is still on its way.
        Assert.Equal(paths.Order(), received.Select(r => Assert.Single(r.Files)).Order());
        Assert.All(received, r => { Assert.Equal(ActionId.Fit4K, r.Action); Assert.False(r.IsWhole); });
    }

    [Fact]
    public void A_large_selection_arrives_whole_and_in_order()
    {
        var received = new List<Selection>();
        using var owner = InstanceChannel.TryBecomeOwner(_name, received.Add);
        Assert.True(InstanceChannel.Send(_name, new Selection(ActionId.Combine, SelectionTests.ManyFiles, IsWhole: true), Limit));
        var selection = Assert.Single(received);
        Assert.Equal(SelectionTests.ManyFiles, selection.Files);
        Assert.True(selection.IsWhole);
        Assert.Equal(ActionId.Combine, selection.Action);
    }

    [Fact]
    public void Sending_with_no_owner_reports_failure() =>
        Assert.False(InstanceChannel.Send(_name, new Selection(ActionId.ToPng, ["a.png"], IsWhole: true), TimeSpan.FromMilliseconds(200)));
}
