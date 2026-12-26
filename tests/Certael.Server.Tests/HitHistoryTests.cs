using Certael.Server.Protections;
using System.Numerics;

namespace Certael.Server.Tests;

public class HitHistoryTests
{
    [Fact]
    public void TickToleranceCannotExtendRewindPastConfiguredLimit()
    {
        var now = DateTimeOffset.UtcNow;
        var history = new HitHistory(4, TimeSpan.FromMilliseconds(40), TimeSpan.FromMilliseconds(20));
        var frame = new HitFrame(now, Vector3.Zero, new(5, 0, 0), 1, true, true, 7);
        foreach (var age in new[] { 41, 25, 10, 0 })
            history.Record(frame with { Time = now.AddMilliseconds(-age) });
        Assert.False(history.CanHit(Vector3.UnitX, 5, now, TimeSpan.FromMilliseconds(80), (_, _) => true));
        Assert.True(history.CanHit(Vector3.UnitX, 5, now, TimeSpan.FromMilliseconds(50), (_, _) => true));
    }

    [Fact]
    public void UsesTrustedLatencyAndHistoricalCollisionThenEvictsPriorLives()
    {
        var now = DateTimeOffset.UtcNow;
        var history = new HitHistory(3, TimeSpan.FromMilliseconds(40), TimeSpan.FromMilliseconds(20));
        var prior = new HitFrame(now.AddMilliseconds(-40), Vector3.Zero, new(5, 0, 0), 1, true, true, 7);
        history.Record(prior);
        history.Record(prior with { Time = now.AddMilliseconds(-20), Visible = false });
        history.Record(prior with { Time = now, Center = new(5, 3, 0) });
        bool Hit(double ms, float range = 4, bool clear = true) =>
            history.CanHit(Vector3.UnitX, range, now, TimeSpan.FromMilliseconds(ms),
                (frame, point) => clear && frame.CollisionRevision == 7 && point == new Vector3(4, 0, 0));
        Assert.True(Hit(80));
        Assert.True(Hit(800)); // capped at the same 40 ms
        Assert.False(Hit(40));
        Assert.False(Hit(0));
        Assert.False(Hit(80, 3.99f));
        Assert.False(Hit(80, clear: false));
        Assert.False(Hit(-1));
        Assert.False(history.CanHit(new(float.NaN, 0, 0), 5, now, TimeSpan.Zero, (_, _) => true));
        Assert.Throws<ArgumentException>(() => history.Record(prior));
        history.Reset();
        Assert.False(Hit(80));
    }
}
