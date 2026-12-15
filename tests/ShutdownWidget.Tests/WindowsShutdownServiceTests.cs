using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ShutdownWidget.Core;

namespace ShutdownWidget.Tests;

internal static class WindowsShutdownServiceTests
{
    private const string ExePath = @"C:\Windows\System32\shutdown.exe";

    public static IEnumerable<(string Name, Func<Task> Body)> All()
    {
        yield return ("26 Schedule calls shutdown.exe /s /t N without /f", Service_Schedule_UsesExactArguments);
        yield return ("27 Schedule supports the max duration", Service_Schedule_MaxDuration);
        yield return ("28 Schedule rejects zero delay without launching", Service_Schedule_RejectsZero);
        yield return ("29 Abort calls shutdown.exe /a", Service_Abort_UsesSlashA);
        yield return ("30 Non-zero exit maps to a failed result", Service_NonZeroExit_MapsToFailure);
        yield return ("31 Abort preserves exit code 1116", Service_Abort_Preserves1116);
        yield return ("32 Launch error maps to a failed result", Service_LaunchError_MapsToFailure);
        yield return ("33 Commands and exit codes are logged", Service_LogsCommands);
    }

    private static async Task Service_Schedule_UsesExactArguments()
    {
        var runner = new FakeProcessRunner();
        var service = new WindowsShutdownService(runner, null, ExePath);

        var result = await service.ScheduleAsync(TimeSpan.FromMinutes(15));

        Check.True(result.Success, "schedule should succeed");
        Check.Equal(0, result.ExitCode, "exit code");
        Check.Equal(1, runner.Calls.Count, "one process call");
        var call = runner.Calls[0];
        Check.Equal(ExePath, call.FileName, "executable path");
        Check.SequenceEqual(new[] { "/s", "/t", "900" }, call.Arguments, "arguments");
        Check.False(call.Arguments.Contains("/f"), "must never force-close apps");
    }

    private static async Task Service_Schedule_MaxDuration()
    {
        var runner = new FakeProcessRunner();
        var service = new WindowsShutdownService(runner, null, ExePath);

        var result = await service.ScheduleAsync(TimeSpan.FromMinutes(23 * 60 + 59));

        Check.True(result.Success, "max duration should succeed");
        Check.SequenceEqual(new[] { "/s", "/t", "86340" }, runner.Calls[0].Arguments, "max seconds");
    }

    private static async Task Service_Schedule_RejectsZero()
    {
        var runner = new FakeProcessRunner();
        var service = new WindowsShutdownService(runner, null, ExePath);

        var result = await service.ScheduleAsync(TimeSpan.Zero);

        Check.False(result.Success, "zero should be rejected");
        Check.Equal(0, runner.Calls.Count, "process must not be launched");
    }

    private static async Task Service_Abort_UsesSlashA()
    {
        var runner = new FakeProcessRunner();
        var service = new WindowsShutdownService(runner, null, ExePath);

        var result = await service.AbortAsync();

        Check.True(result.Success, "abort should succeed");
        Check.Equal(1, runner.Calls.Count, "one process call");
        Check.SequenceEqual(new[] { "/a" }, runner.Calls[0].Arguments, "abort arguments");
    }

    private static async Task Service_NonZeroExit_MapsToFailure()
    {
        var runner = new FakeProcessRunner
        {
            Handler = (_, _) => new ProcessRunResult(5, string.Empty, "拒绝访问。"),
        };
        var service = new WindowsShutdownService(runner, null, ExePath);

        var result = await service.ScheduleAsync(TimeSpan.FromMinutes(10));

        Check.False(result.Success, "non-zero exit should fail");
        Check.Equal(5, result.ExitCode, "exit code preserved");
        Check.Equal("拒绝访问。", result.ErrorMessage, "stderr is surfaced");
    }

    private static async Task Service_Abort_Preserves1116()
    {
        var runner = new FakeProcessRunner
        {
            Handler = (_, _) => new ProcessRunResult(1116, string.Empty, "没有正在进行的系统关机。"),
        };
        var service = new WindowsShutdownService(runner, null, ExePath);

        var result = await service.AbortAsync();

        Check.Equal(WindowsShutdownService.NoShutdownInProgressExitCode, result.ExitCode, "1116 is preserved for the controller");
        Check.Equal(1116, result.ExitCode, "documented constant is 1116");
        Check.Contains(result.ErrorMessage ?? string.Empty, "没有正在进行", "stderr kept");
    }

    private static async Task Service_LaunchError_MapsToFailure()
    {
        var runner = new FakeProcessRunner
        {
            Handler = (_, _) => new ProcessRunResult(-1, string.Empty, string.Empty, "系统找不到指定的文件。"),
        };
        var service = new WindowsShutdownService(runner, null, ExePath);

        var result = await service.ScheduleAsync(TimeSpan.FromMinutes(10));

        Check.False(result.Success, "launch error should fail");
        Check.Equal(-1, result.ExitCode, "exit code for launch error");
        Check.Contains(result.ErrorMessage ?? string.Empty, "系统找不到指定的文件", "launch error text kept");
    }

    private static async Task Service_LogsCommands()
    {
        var logs = new List<string>();
        var runner = new FakeProcessRunner
        {
            Handler = (_, args) => args.Contains("/a")
                ? new ProcessRunResult(1116, string.Empty, "没有正在进行的系统关机。")
                : new ProcessRunResult(0, string.Empty, string.Empty),
        };
        var service = new WindowsShutdownService(runner, logs.Add, ExePath);

        await service.ScheduleAsync(TimeSpan.FromMinutes(5));
        await service.AbortAsync();

        var text = string.Join("\n", logs);
        Check.Contains(text, "shutdown.exe /s /t 300", "schedule command logged");
        Check.Contains(text, "exit=0", "success exit code logged");
        Check.Contains(text, "shutdown.exe /a", "abort command logged");
        Check.Contains(text, "exit=1116", "1116 exit code logged");
    }
}
