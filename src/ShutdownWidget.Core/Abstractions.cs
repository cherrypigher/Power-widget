using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ShutdownWidget.Core;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

public sealed record ShutdownCommandResult(bool Success, int ExitCode, string? ErrorMessage);

public interface IShutdownService
{
    Task<ShutdownCommandResult> ScheduleAsync(TimeSpan delay, CancellationToken cancellationToken = default);

    Task<ShutdownCommandResult> AbortAsync(CancellationToken cancellationToken = default);
}

public interface IProcessRunner
{
    Task<ProcessRunResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default);
}

public sealed record ProcessRunResult(int ExitCode, string StandardOutput, string StandardError, string? LaunchError = null);
