using System.Numerics;

namespace Certael.Server.Protections;

/// <summary>A server simulation frame for a single shooter and target life pair.</summary>
public readonly record struct HitFrame(DateTimeOffset Time, Vector3 Muzzle, Vector3 Center,
    float Radius, bool Visible, bool Damageable, ulong CollisionRevision);

/// <summary>
/// Owned by one authoritative match actor. Reset on teleport, respawn, ownership change or map change.
/// The client supplies only aim. The server supplies the actor pair, timestamp, RTT and world geometry.
/// </summary>
public sealed class HitHistory
{
    private readonly HitFrame[] frames;
    private readonly TimeSpan maximumRewind;
    private readonly TimeSpan maximumTickGap;
    private int head, count;

    public HitHistory(int capacity, TimeSpan maximumRewind, TimeSpan maximumTickGap)
    {
        if (capacity is < 2 or > 512) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (maximumRewind < TimeSpan.Zero || maximumRewind > TimeSpan.FromMilliseconds(500))
            throw new ArgumentOutOfRangeException(nameof(maximumRewind));
        if (maximumTickGap <= TimeSpan.Zero || maximumTickGap > TimeSpan.FromMilliseconds(100))
            throw new ArgumentOutOfRangeException(nameof(maximumTickGap));
        frames = new HitFrame[capacity];
        this.maximumRewind = maximumRewind;
        this.maximumTickGap = maximumTickGap;
    }

    public void Reset() => count = head = 0;
    private HitFrame At(int age) => frames[(head + frames.Length - 1 - age) % frames.Length];

    public void Record(HitFrame frame)
    {
        if (count > 0 && At(0).Time >= frame.Time || !Finite(frame.Center) || !Finite(frame.Muzzle)
            || !float.IsFinite(frame.Radius) || frame.Radius <= 0)
            throw new ArgumentException("Invalid or out-of-order simulation frame.", nameof(frame));
        frames[head] = frame;
        head = (head + 1) % frames.Length;
        count = Math.Min(count + 1, frames.Length);
    }

    /// <summary>Returns false for misses, unavailable targets, stale history or missing collision data.
    /// The callback checks the historical world up to the first intersection with the sphere.</summary>
    public bool CanHit(Vector3 aim, float range, DateTimeOffset received, TimeSpan serverMeasuredRoundTrip,
        Func<HitFrame, Vector3, bool> clearPath)
    {
        if (count == 0 || serverMeasuredRoundTrip < TimeSpan.Zero || !float.IsFinite(range) || range <= 0 ||
            !Finite(aim) || Math.Abs(aim.LengthSquared() - 1f) > 0.001f) return false;
        var latest = At(0);
        if (received < latest.Time || received - latest.Time > maximumTickGap || !latest.Damageable)
            return false;
        long rewind = Math.Min(maximumRewind.Ticks, serverMeasuredRoundTrip.Ticks / 2);
        for (int i = 0; i < count; i++)
        {
            HitFrame frame = At(i);
            var age = received - frame.Time;
            if (age.Ticks < rewind) continue;
            if (age.Ticks - rewind > maximumTickGap.Ticks || age > maximumRewind ||
                !frame.Visible || !frame.Damageable) return false;

            var ray = Vector3.Normalize(aim);
            var offset = frame.Center - frame.Muzzle;
            float projection = Vector3.Dot(offset, ray);
            float perpendicular = (offset - projection * ray).LengthSquared();
            float chordSquared = frame.Radius * frame.Radius - perpendicular;
            if (!float.IsFinite(chordSquared) || chordSquared < 0) return false;
            float half = MathF.Sqrt(chordSquared);
            float first = MathF.Max(0, projection - half);
            var point = frame.Muzzle + first * ray;
            return projection + half >= 0 && first <= range && Finite(point) && clearPath(frame, point);
        }
        return false;
    }

    private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}
