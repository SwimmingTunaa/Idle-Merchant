using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Rolling shop counters for the duty board's village stats: walk-in arrivals and walkouts by reason over the last
/// <see cref="Window"/> game seconds, read back per minute. Not saved; stamps older than the window just age out.
/// </summary>
public static class ShopStats
{
    public const float Window = 120f;

    private static readonly Queue<float> arrivals = new();
    private static readonly Queue<float>[] walkouts = { new(), new(), new(), new() };   // indexed by WalkoutReason

    public static void RecordArrival() => arrivals.Enqueue(Time.time);
    public static void RecordWalkout(WalkoutReason reason) { if (reason != WalkoutReason.None) walkouts[(int)reason].Enqueue(Time.time); }

    public static float ArrivalsPerMin => PerMin(arrivals);
    public static float WalkoutsPerMin(WalkoutReason reason) => reason == WalkoutReason.None ? 0f : PerMin(walkouts[(int)reason]);

    // Window stretches down to the time actually played, so the first minutes don't read low
    private static float PerMin(Queue<float> q)
    {
        float now = Time.time;
        while (q.Count > 0 && now - q.Peek() > Window) q.Dequeue();
        return q.Count * 60f / Mathf.Clamp(now, 30f, Window);
    }
}
