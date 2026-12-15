using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ShutdownWidget.Core;

public sealed class WindowsShutdownService : IShutdownService
{
    public const int NoShutdownInProgressExitCode = 1116;

    private readonly IProcessRunner _runner;
    private readonly Action<string>? _log;
    private readonly string _executablePath;

    public WindowsShutdownService(IProcessRunner runner, Action<string>? log = null, string? shutdownExecutablePath = null)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _log = log;
        _executablePath = string.IsNullOrWhiteSpace(shutdownExecutablePath)
            ? DefaultExecutablePath
            : shutdownExecutablePath;
    }

    public static string DefaultExecutablePath => Path.Combine(Environment.SystemDirectory, "shutdown.exe");

    public Task<ShutdownCommandResult> ScheduleAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    {
        if (delay <= TimeSpan.Zero)
        {
            return Task.FromResult(new ShutdownCommandResult(false, -1, "关机时长必须大于 0。"));
        }

        if (delay.Ticks % TimeSpan.TicksPerSecond != 0)
        {
            return Task.FromResult(new ShutdownCommandResult(false, -1, "关机时长必须为整秒。"));
        }

        var seconds = (long)Math.Round(delay.TotalSeconds);
        if (seconds <= 0 || seconds > int.MaxValue)
        {
            return Task.FromResult(new ShutdownCommandResult(false, -1, "关机时长超出支持范围。"));
        }

        return RunAsync(new[] { "/s", "/t", seconds.ToString(CultureInfo.InvariantCulture) }, cancellationToken);
    }

    public Task<ShutdownCommandResult> AbortAsync(CancellationToken cancellationToken = default) =>
        RunAsync(new[] { "/a" }, cancellationToken);

    private async Task<ShutdownCommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        _log?.Invoke($"exec: shutdown.exe {string.Join(" ", arguments)}");

        ProcessRunResult run;
        try
        {
            run = await _runner.RunAsync(_executablePath, arguments, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _log?.Invoke("exec: cancelled");
            throw;
        }
        catch (Exception ex)
        {
            _log?.Invoke($"exec: exception {ex.GetType().Name}: {ex.Message}");
            return new ShutdownCommandResult(false, -1, $"调用系统关机命令失败：{ex.Message}");
        }

        if (!string.IsNullOrWhiteSpace(run.LaunchError))
        {
            _log?.Invoke($"exit={run.ExitCode} error={Flatten(run.LaunchError)}");
            return new ShutdownCommandResult(false, run.ExitCode, $"无法调用系统关机命令：{run.LaunchError}");
        }

        if (run.ExitCode == 0)
        {
            _log?.Invoke("exit=0");
            return new ShutdownCommandResult(true, 0, null);
        }

        var detail = !string.IsNullOrWhiteSpace(run.StandardError) ? run.StandardError.Trim() : run.StandardOutput.Trim();
        if (detail.Length == 0)
        {
            detail = $"shutdown.exe 返回退出码 {run.ExitCode}";
        }

        _log?.Invoke($"exit={run.ExitCode} error={Flatten(detail)}");
        return new ShutdownCommandResult(false, run.ExitCode, detail);
    }

    private static string Flatten(string text) => text.Replace("\r", " ").Replace("\n", " ").Trim();
}
