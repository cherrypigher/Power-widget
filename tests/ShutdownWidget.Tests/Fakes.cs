using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ShutdownWidget.Core;

namespace ShutdownWidget.Tests;

internal sealed class FakeClock : IClock
{
    public FakeClock(DateTimeOffset? start = null)
    {
        UtcNow = start ?? new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    }

    public DateTimeOffset UtcNow { get; set; }

    public void Advance(TimeSpan delta) => UtcNow += delta;
}

internal sealed class FakeShutdownService : IShutdownService
{
    public List<TimeSpan> ScheduleCalls { get; } = new();
    public int AbortCalls { get; private set; }
    public Func<TimeSpan, Task<ShutdownCommandResult>>? OnSchedule { get; set; }
    public Func<Task<ShutdownCommandResult>>? OnAbort { get; set; }

    public Task<ShutdownCommandResult> ScheduleAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    {
        ScheduleCalls.Add(delay);
        if (OnSchedule is not null)
        {
            return OnSchedule(delay);
        }

        return Task.FromResult(new ShutdownCommandResult(true, 0, null));
    }

    public Task<ShutdownCommandResult> AbortAsync(CancellationToken cancellationToken = default)
    {
        AbortCalls++;
        if (OnAbort is not null)
        {
            return OnAbort();
        }

        return Task.FromResult(new ShutdownCommandResult(true, 0, null));
    }
}

internal sealed record ProcessCall(string FileName, IReadOnlyList<string> Arguments);

internal sealed class FakeProcessRunner : IProcessRunner
{
    public List<ProcessCall> Calls { get; } = new();
    public Func<string, IReadOnlyList<string>, ProcessRunResult>? Handler { get; set; }

    public Task<ProcessRunResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
    {
        Calls.Add(new ProcessCall(fileName, new List<string>(arguments)));
        var result = Handler?.Invoke(fileName, arguments) ?? new ProcessRunResult(0, string.Empty, string.Empty);
        return Task.FromResult(result);
    }
}
