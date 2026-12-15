using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Media;

namespace ShutdownWidget.App.Services;

/// <summary>
/// Opt-in runtime probe (enabled only when SHUTDOWNWIDGET_PERF_LOG=1).
/// Collects startup marks, interaction latencies, frame pacing, CPU time, allocations,
/// GC, working set / private bytes, handles and threads per UI state. Zero work when disabled.
/// </summary>
public sealed class MiniPerfProbe : IDisposable
{
    private static readonly bool ProbeEnabled =
        Environment.GetEnvironmentVariable("SHUTDOWNWIDGET_PERF_LOG") == "1";

    private static readonly Stopwatch StartupClock = Stopwatch.StartNew();
    private static readonly object MetaGate = new();
    private static readonly List<string> StartupMarks = new();
    private static readonly List<string> Interactions = new();
    private static bool _processAgeCaptured;

    private readonly string _logDirectory;
    private readonly Dictionary<string, StateStats> _stats = new();
    private readonly Process _process = Process.GetCurrentProcess();
    private readonly Stopwatch _wallClock = Stopwatch.StartNew();

    private StateStats? _current;
    private long _lastFrameTicks;
    private bool _firstRenderMarked;
    private bool _subscribed;
    private string? _pendingInteraction;
    private long _pendingInteractionTicks;
    private bool _disposed;

    public MiniPerfProbe(string logDirectory)
    {
        _logDirectory = logDirectory;
        if (ProbeEnabled)
        {
            // Subscribe only until the first frame is observed; the handler is removed afterwards
            // unless an animated state or an interaction is being measured. Keeping a permanent
            // Rendering handler would itself force WPF to render continuously.
            UpdateSubscription();
        }
    }

    /// <summary>Records a startup milestone (milliseconds since the probe class was first touched in App.OnStartup).</summary>
    public static void MarkStartup(string name)
    {
        if (!ProbeEnabled)
        {
            return;
        }

        lock (MetaGate)
        {
            if (!_processAgeCaptured)
            {
                _processAgeCaptured = true;
                try
                {
                    var age = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
                    StartupMarks.Add($"process_age_at_origin_ms={age.ToString("F1", CultureInfo.InvariantCulture)}");
                }
                catch
                {
                    // StartTime can be unavailable; ignore.
                }
            }

            StartupMarks.Add($"{name}={StartupClock.Elapsed.TotalMilliseconds.ToString("F3", CultureInfo.InvariantCulture)}");
        }
    }

    /// <summary>Starts timing an interaction; closed at the first rendered frame after the call.</summary>
    public void BeginInteraction(string name)
    {
        if (!ProbeEnabled)
        {
            return;
        }

        _pendingInteraction = name;
        _pendingInteractionTicks = Stopwatch.GetTimestamp();
        UpdateSubscription();
    }

    /// <summary>Records an interaction that does not produce a rendered frame (e.g. hide to tray).</summary>
    public static void RecordInteractionNow(string name, double milliseconds)
    {
        if (!ProbeEnabled)
        {
            return;
        }

        lock (MetaGate)
        {
            Interactions.Add($"{name}={milliseconds.ToString("F3", CultureInfo.InvariantCulture)}");
        }
    }

    /// <summary>Switches the measured UI state; null closes the current episode.</summary>
    public void SetState(string? state)
    {
        if (!ProbeEnabled)
        {
            return;
        }

        if (_current is not null && _current.Name == state)
        {
            return;
        }

        CloseEpisode();
        _lastFrameTicks = 0;
        if (state is null)
        {
            _current = null;
            UpdateSubscription();
            return;
        }

        if (!_stats.TryGetValue(state, out var stats))
        {
            stats = new StateStats(state);
            _stats[state] = stats;
        }

        stats.Begin(_wallClock, _process);
        _current = stats;
        _current.OpenEpisode = true;
        UpdateSubscription();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!ProbeEnabled)
        {
            return;
        }

        UpdateSubscription();
        CloseEpisode();
        WriteReports();
    }

    private bool NeedsFrames =>
        !_firstRenderMarked ||
        _pendingInteraction is not null ||
        _current is { OpenEpisode: true, Animated: true };

    private void UpdateSubscription()
    {
        var need = ProbeEnabled && !_disposed && NeedsFrames;
        if (need == _subscribed)
        {
            return;
        }

        _subscribed = need;
        if (need)
        {
            CompositionTarget.Rendering += OnRendering;
        }
        else
        {
            CompositionTarget.Rendering -= OnRendering;
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (!_firstRenderMarked)
        {
            _firstRenderMarked = true;
        }

        if (_pendingInteraction is { } interaction)
        {
            _pendingInteraction = null;
            var ms = (Stopwatch.GetTimestamp() - _pendingInteractionTicks) * 1000.0 / Stopwatch.Frequency;
            lock (MetaGate)
            {
                Interactions.Add($"{interaction}={ms.ToString("F3", CultureInfo.InvariantCulture)}");
            }
        }

        if (_current is { OpenEpisode: true } stats)
        {
            var nowTicks = Stopwatch.GetTimestamp();
            if (_lastFrameTicks != 0)
            {
                var ms = (nowTicks - _lastFrameTicks) * 1000.0 / Stopwatch.Frequency;
                stats.Intervals.Add(ms);
            }

            _lastFrameTicks = nowTicks;
            stats.SampleIfDue(_process, nowTicks);
        }

        UpdateSubscription();
    }

    private void CloseEpisode()
    {
        if (_current is not { OpenEpisode: true } stats)
        {
            return;
        }

        stats.OpenEpisode = false;
        stats.Complete(_wallClock, _process);
    }

    private void WriteReports()
    {
        try
        {
            Directory.CreateDirectory(_logDirectory);
        }
        catch
        {
            return;
        }

        foreach (var stats in _stats.Values)
        {
            if (!stats.HasEpisode)
            {
                continue;
            }

            var lines = stats.BuildReport();
            TryWrite(Path.Combine(_logDirectory, $"perf-state-{stats.Name}.txt"), lines);
            if (stats.Name == "mini-idle")
            {
                TryWrite(Path.Combine(_logDirectory, "perf-mini-idle.txt"), stats.BuildReport(legacyScene: "idle"));
            }
            else if (stats.Name == "mini-active")
            {
                TryWrite(Path.Combine(_logDirectory, "perf-mini-active.txt"), stats.BuildReport(legacyScene: "active"));
            }
        }

        var meta = new List<string>
        {
            "pid=" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture),
            "utc=" + DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            "os=" + Environment.OSVersion.VersionString,
            "cpu_count=" + Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture),
            "runtime=" + Environment.Version,
            "exe=" + Environment.ProcessPath,
        };
        lock (MetaGate)
        {
            meta.Add("--- startup marks (ms) ---");
            meta.AddRange(StartupMarks);
            meta.Add("--- interaction latencies (ms) ---");
            meta.AddRange(Interactions);
        }

        TryWrite(Path.Combine(_logDirectory, "perf-meta.txt"), meta);
    }

    private void TryWrite(string path, IReadOnlyList<string> lines)
    {
        try
        {
            File.WriteAllLines(path, lines);
        }
        catch
        {
            // Probe output must never take the widget down.
        }
    }

    private sealed class StateStats
    {
        private readonly List<double> _intervals = new();
        private double _wallMs;
        private double _cpuMs;
        private long _allocStart;
        private long _allocEnd;
        private int _gcStart0;
        private int _gcStart1;
        private int _gcStart2;
        private int _gcEnd0;
        private int _gcEnd1;
        private int _gcEnd2;
        private long _peakWs;
        private long _ws;
        private long _privateBytes;
        private long _gcHeap;
        private int _handles;
        private int _threads;
        private double _episodeWallStartMs;
        private TimeSpan _episodeCpuStart;
        private long _lastSampleTicks;

        public StateStats(string name)
        {
            Name = name;
        }

        public string Name { get; }

        public bool Animated => Name == "mini-idle" || Name == "mini-active";

        public bool OpenEpisode { get; set; }

        public bool HasEpisode { get; private set; }

        public List<double> Intervals => _intervals;

        public void Begin(Stopwatch wallClock, Process process)
        {
            _episodeWallStartMs = wallClock.Elapsed.TotalMilliseconds;
            _episodeCpuStart = process.TotalProcessorTime;
            _allocStart = GC.GetTotalAllocatedBytes(precise: false);
            _gcStart0 = GC.CollectionCount(0);
            _gcStart1 = GC.CollectionCount(1);
            _gcStart2 = GC.CollectionCount(2);
            _lastSampleTicks = 0;
            _peakWs = 0;
            Sample(process, includeProcessDetails: true);
        }

        public void Sample(Process process, bool includeProcessDetails)
        {
            try
            {
                process.Refresh();
                _ws = process.WorkingSet64;
                _privateBytes = process.PrivateMemorySize64;
                _gcHeap = GC.GetTotalMemory(forceFullCollection: false);
                if (includeProcessDetails)
                {
                    _handles = process.HandleCount;
                    _threads = process.Threads.Count;
                }

                if (_ws > _peakWs)
                {
                    _peakWs = _ws;
                }
            }
            catch
            {
                // Counters can fail transiently; keep last values.
            }
        }

        public void SampleIfDue(Process process, long nowTicks)
        {
            if (_lastSampleTicks == 0)
            {
                _lastSampleTicks = nowTicks;
                return;
            }

            var sinceSampleMs = (nowTicks - _lastSampleTicks) * 1000.0 / Stopwatch.Frequency;
            if (sinceSampleMs >= 1000.0)
            {
                _lastSampleTicks = nowTicks;
                Sample(process, includeProcessDetails: false);
            }
        }

        public void Complete(Stopwatch wallClock, Process process)
        {
            HasEpisode = true;
            _wallMs += wallClock.Elapsed.TotalMilliseconds - _episodeWallStartMs;
            _cpuMs += Math.Max(0, (process.TotalProcessorTime - _episodeCpuStart).TotalMilliseconds);
            _allocEnd = GC.GetTotalAllocatedBytes(precise: false);
            _gcEnd0 = GC.CollectionCount(0);
            _gcEnd1 = GC.CollectionCount(1);
            _gcEnd2 = GC.CollectionCount(2);
            Sample(process, includeProcessDetails: true);
        }

        public List<string> BuildReport(string? legacyScene = null)
        {
            var sorted = _intervals.OrderBy(v => v).ToArray();
            var frameCount = sorted.Length;
            var durationS = _wallMs / 1000.0;
            var lines = new List<string>();
            if (legacyScene is not null)
            {
                lines.Add("scene=" + legacyScene);
            }

            lines.Add("state=" + Name);
            lines.Add("frames=" + frameCount.ToString(CultureInfo.InvariantCulture));
            lines.Add("duration_s=" + durationS.ToString("F2", CultureInfo.InvariantCulture));
            lines.Add("avg_ms=" + (frameCount > 0 ? sorted.Average().ToString("F3", CultureInfo.InvariantCulture) : "0"));
            lines.Add("p95_ms=" + Percentile(sorted, 0.95).ToString("F3", CultureInfo.InvariantCulture));
            lines.Add("p99_ms=" + Percentile(sorted, 0.99).ToString("F3", CultureInfo.InvariantCulture));
            lines.Add("max_ms=" + (frameCount > 0 ? sorted[^1].ToString("F3", CultureInfo.InvariantCulture) : "0"));
            lines.Add("over_33ms_frames=" + sorted.Count(v => v > 33.0).ToString(CultureInfo.InvariantCulture));
            lines.Add("over_66ms_frames=" + sorted.Count(v => v > 66.0).ToString(CultureInfo.InvariantCulture));
            lines.Add("frame_hist=" + string.Join(",", new[]
            {
                sorted.Count(v => v < 6.0),
                sorted.Count(v => v >= 6.0 && v < 11.0),
                sorted.Count(v => v >= 11.0 && v < 15.0),
                sorted.Count(v => v >= 15.0 && v < 18.0),
                sorted.Count(v => v >= 18.0 && v < 25.0),
                sorted.Count(v => v >= 25.0),
            }.Select(c => c.ToString(CultureInfo.InvariantCulture))));
            if (frameCount > 0)
            {
                lines.Add("intervals_head=" + string.Join(",", _intervals.Take(48).Select(v => v.ToString("F2", CultureInfo.InvariantCulture))));
            }
            lines.Add("cpu_percent_one_core=" + (_wallMs > 0 ? (_cpuMs / _wallMs * 100.0).ToString("F1", CultureInfo.InvariantCulture) : "0.0"));
            lines.Add("cpu_ms=" + _cpuMs.ToString("F1", CultureInfo.InvariantCulture));
            lines.Add("allocated_bytes_per_s=" + (_wallMs > 0 ? ((_allocEnd - _allocStart) / (_wallMs / 1000.0)).ToString("F0", CultureInfo.InvariantCulture) : "0"));
            lines.Add("allocated_bytes_total=" + (_allocEnd - _allocStart).ToString(CultureInfo.InvariantCulture));
            lines.Add("gc0=" + Math.Max(0, _gcEnd0 - _gcStart0).ToString(CultureInfo.InvariantCulture));
            lines.Add("gc1=" + Math.Max(0, _gcEnd1 - _gcStart1).ToString(CultureInfo.InvariantCulture));
            lines.Add("gc2=" + Math.Max(0, _gcEnd2 - _gcStart2).ToString(CultureInfo.InvariantCulture));
            lines.Add("working_set_mb=" + (_ws / 1048576.0).ToString("F1", CultureInfo.InvariantCulture));
            lines.Add("peak_working_set_mb=" + (_peakWs / 1048576.0).ToString("F1", CultureInfo.InvariantCulture));
            lines.Add("private_mb=" + (_privateBytes / 1048576.0).ToString("F1", CultureInfo.InvariantCulture));
            lines.Add("gc_heap_mb=" + (_gcHeap / 1048576.0).ToString("F2", CultureInfo.InvariantCulture));
            lines.Add("handles=" + _handles.ToString(CultureInfo.InvariantCulture));
            lines.Add("threads=" + _threads.ToString(CultureInfo.InvariantCulture));
            return lines;
        }

        private static double Percentile(double[] sorted, double percentile)
        {
            if (sorted.Length == 0)
            {
                return 0;
            }

            var rank = (int)Math.Ceiling(percentile * sorted.Length) - 1;
            return sorted[Math.Clamp(rank, 0, sorted.Length - 1)];
        }
    }
}
