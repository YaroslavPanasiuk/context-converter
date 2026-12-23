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
        var first = InstanceChannel.TryBecomeOwner(_name, (_, _) => { });
        Assert.NotNull(first);
        Assert.Null(InstanceChannel.TryBecomeOwner(_name, (_, _) => { }));
        first.Dispose();
        using var next = InstanceChannel.TryBecomeOwner(_name, (_, _) => { });
        Assert.NotNull(next);
    }

    [Fact]
    public async Task Many_files_sent_at_once_all_arrive_intact()
    {
        var received = new ConcurrentBag<(ActionId, string)>();
        using var owner = InstanceChannel.TryBecomeOwner(_name, (a, p) => received.Add((a, p)));
        var paths = Enumerable.Range(0, 50).Select(i => $@"C:\Мої фото & 100%\їжак {i}.png").ToList();
        var sent = await Task.WhenAll(paths.Select(p =>
            Task.Factory.StartNew(() => InstanceChannel.Send(_name, ActionId.Fit4K, p, Limit), TaskCreationOptions.LongRunning)));
        Assert.All(sent, Assert.True);
        // Send returns only after the owner has the file, so nothing is still on its way.
        Assert.Equal(paths.Order(), received.Select(r => r.Item2).Order());
        Assert.All(received, r => Assert.Equal(ActionId.Fit4K, r.Item1));
    }

    [Fact]
    public void Sending_with_no_owner_reports_failure() =>
        Assert.False(InstanceChannel.Send(_name, ActionId.ToPng, "a.png", TimeSpan.FromMilliseconds(200)));
}
