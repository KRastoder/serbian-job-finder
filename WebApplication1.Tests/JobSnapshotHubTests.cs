using SerbianJobFinder.Services;
using Xunit;

namespace WebApplication1.Tests;

public sealed class JobSnapshotHubTests
{
    [Fact]
    public async Task Publish_DeliversOnlyToTheMatchingLane()
    {
        var hub = new JobSnapshotHub();
        using var live = hub.Subscribe("all", fresh: true);
        using var full = hub.Subscribe("all", fresh: false);
        var stamp = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

        hub.Publish("all", fresh: true, new JobSnapshotEvent(stamp));

        Assert.True(await live.Reader.WaitToReadAsync());
        Assert.True(live.Reader.TryRead(out var received));
        Assert.Equal(stamp, received.FetchedAt);
        Assert.False(full.Reader.TryRead(out _));
    }

    [Fact]
    public void Publish_IsScopedByRole()
    {
        var hub = new JobSnapshotHub();
        using var frontend = hub.Subscribe("frontend", fresh: true);

        hub.Publish("all", fresh: true, new JobSnapshotEvent(DateTimeOffset.UtcNow));

        Assert.False(frontend.Reader.TryRead(out _));
    }

    [Fact]
    public void Dispose_RemovesTheSubscription()
    {
        var hub = new JobSnapshotHub();
        var subscription = hub.Subscribe("all", fresh: true);

        subscription.Dispose();
        hub.Publish("all", fresh: true, new JobSnapshotEvent(DateTimeOffset.UtcNow));

        Assert.False(subscription.Reader.TryRead(out _));
    }
}
