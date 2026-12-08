using System.Diagnostics;

namespace Ghostty.Rendering;

/// <summary>
/// Counts presented frames and keeps the most recent present-to-present
/// intervals, for percentile checks (occlusion and throughput tests).
/// UI thread only.
/// </summary>
internal sealed class FrameStats
{
    const int Capacity = 4096;
    readonly double[] _intervals = new double[Capacity];
    int _count;
    int _next;
    long _last;

    /// <summary>Frames presented since creation or the last Reset.</summary>
    public long Frames { get; private set; }

    public void Record()
    {
        long now = Stopwatch.GetTimestamp();
        if (_last != 0)
        {
            _intervals[_next] = Stopwatch.GetElapsedTime(_last, now).TotalMilliseconds;
            _next = (_next + 1) % Capacity;
            if (_count < Capacity) _count++;
        }
        _last = now;
        Frames++;
    }

    public void Reset()
    {
        Frames = 0;
        _count = 0;
        _next = 0;
        _last = 0;
    }

    /// <summary>Percentile (0-100) of the recorded intervals in ms, or 0.</summary>
    public double Percentile(double p)
    {
        if (_count == 0) return 0;
        var copy = new double[_count];
        Array.Copy(_intervals, copy, _count);
        Array.Sort(copy);
        int i = (int)Math.Ceiling(p / 100.0 * _count) - 1;
        return Math.Round(copy[Math.Clamp(i, 0, _count - 1)], 2);
    }

    public int Intervals => _count;
}
