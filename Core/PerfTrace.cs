using System.Diagnostics;

namespace WindowsDock.Core;

/// <summary>设置 WINDOWSDOCK_PERF=1 后按十秒窗口汇总耗时，默认不采样。</summary>
internal static class PerfTrace
{
    public static readonly bool Enabled = Environment.GetEnvironmentVariable("WINDOWSDOCK_PERF") == "1";
    static readonly object Gate = new();
    static readonly Dictionary<string, (long Count, long Ticks, long Max)> Samples = new();
    static long _lastReport = Stopwatch.GetTimestamp();

    public static Scope Measure(string name) => Enabled ? new(name, Stopwatch.GetTimestamp()) : default;

    internal readonly struct Scope(string name, long start) : IDisposable
    {
        public void Dispose()
        {
            if (start == 0) return;
            long now = Stopwatch.GetTimestamp(), elapsed = now - start;
            lock (Gate)
            {
                var old = Samples.GetValueOrDefault(name);
                Samples[name] = (old.Count + 1, old.Ticks + elapsed, Math.Max(old.Max, elapsed));
                if (Stopwatch.GetElapsedTime(_lastReport, now).TotalSeconds < 10) return;
                foreach (var (key, sample) in Samples)
                {
                    double ms = 1000.0 / Stopwatch.Frequency;
                    Log.Info($"Perf: {key} n={sample.Count} avg={sample.Ticks * ms / sample.Count:F2}ms max={sample.Max * ms:F2}ms");
                }
                Samples.Clear();
                _lastReport = now;
            }
        }
    }
}
