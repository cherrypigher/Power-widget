using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Media;
using ShutdownWidget.Core;

namespace ShutdownWidget.App.Services;

public sealed class MiniPerfProbe : IDisposable
{
    private readonly bool _enabled;
    private readonly string _logDirectory;
    private readonly Dictionary<MiniScene, List<double>> _intervals = new();
    private readonly Dictionary<MiniScene, double> _wallMs = new();
    private readonly Dictionary<MiniScene, double> _cpuMs = new();
    private readonly Stopwatch _wallClock = Stopwatch.StartNew();

    private MiniScene? _scene;
    private long _lastFrameTicks;
    private TimeSpan _episodeCpuStart;
    private double _episodeWallStartMs;
    private bool _episodeActive;
    private bool _disposed;

    public MiniPerfProbe(string logDirectory)
    {
        _logDirectory = logDirectory;
        _enabled = Environment.GetEnvironmentVariable("SHUTDOWNWIDGET_PERF_LOG") == "1";
        if (_enabled)
        {
            CompositionTarget.Rendering += OnRendering;
        }
    }

    public void SetScene(MiniScene? scene)
    {
        if (!_enabled || _scene == scene)
        {
            return;
        }

        CloseEpisode();
        _scene = scene;
        _lastFrameTicks = 0;
        if (scene is not null)
        {
            _episodeWallStartMs = _wallClock.Elapsed.TotalMilliseconds;
            _episodeCpuStart = Process.GetCurrentProcess().TotalProcessorTime;
            _episodeActive = true;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_enabled)
        {
            return;
        }

        CompositionTarget.Rendering -= OnRendering;
        CloseEpisode();
        WriteReports();
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (_scene is not { } scene)
        {
            _lastFrameTicks = 0;
            return;
        }

        var nowTicks = Stopwatch.GetTimestamp();
        if (_lastFrameTicks != 0)
        {
            var ms = (nowTicks - _lastFrameTicks) * 1000.0 / Stopwatch.Frequency;
            if (!_intervals.TryGetValue(scene, out var list))
            {
                list = new List<double>();
                _intervals[scene] = list;
            }

            list.Add(ms);
        }

        _lastFrameTicks = nowTicks;
    }

    private void CloseEpisode()
    {
        if (!_episodeActive || _scene is not { } scene)
        {
            return;
        }

        _episodeActive = false;
        var wall = _wallClock.Elapsed.TotalMilliseconds - _episodeWallStartMs;
        var cpu = (Process.GetCurrentProcess().TotalProcessorTime - _episodeCpuStart).TotalMilliseconds;
        if (wall > 0)
        {
            _wallMs[scene] = _wallMs.GetValueOrDefault(scene) + wall;
            _cpuMs[scene] = _cpuMs.GetValueOrDefault(scene) + Math.Max(0, cpu);
        }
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

        foreach (var scene in new[] { MiniScene.Idle, MiniScene.Active })
        {
            if (!_intervals.TryGetValue(scene, out var list) || list.Count == 0)
            {
                continue;
            }

            var sorted = list.OrderBy(v => v).ToArray();
            var wall = _wallMs.GetValueOrDefault(scene);
            var cpu = _cpuMs.GetValueOrDefault(scene);
            var over33 = sorted.Count(v => v > 33.0);
            var lines = new[]
            {
                "scene=" + (scene == MiniScene.Active ? "active" : "idle"),
                "frames=" + sorted.Length.ToString(CultureInfo.InvariantCulture),
                "duration_s=" + (wall / 1000.0).ToString("F2", CultureInfo.InvariantCulture),
                "avg_ms=" + sorted.Average().ToString("F3", CultureInfo.InvariantCulture),
                "p95_ms=" + Percentile(sorted, 0.95).ToString("F3", CultureInfo.InvariantCulture),
                "p99_ms=" + Percentile(sorted, 0.99).ToString("F3", CultureInfo.InvariantCulture),
                "max_ms=" + sorted[^1].ToString("F3", CultureInfo.InvariantCulture),
                "over_33ms_frames=" + over33.ToString(CultureInfo.InvariantCulture),
                "cpu_percent_one_core=" + (wall > 0 ? (cpu / wall * 100.0).ToString("F1", CultureInfo.InvariantCulture) : "0.0"),
                "working_set_mb=" + (Process.GetCurrentProcess().WorkingSet64 / 1048576.0).ToString("F1", CultureInfo.InvariantCulture),
            };
            var path = Path.Combine(_logDirectory, "perf-mini-" + (scene == MiniScene.Active ? "active" : "idle") + ".txt");
            File.WriteAllLines(path, lines);
        }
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
