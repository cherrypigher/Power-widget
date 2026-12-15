using System;
using System.Threading;
using System.Threading.Tasks;

namespace ShutdownWidget.Core;

public sealed class CountdownController
{
    private readonly IClock _clock;
    private readonly IShutdownService _shutdownService;

    public CountdownController(IClock clock, IShutdownService shutdownService)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _shutdownService = shutdownService ?? throw new ArgumentNullException(nameof(shutdownService));
    }

    public CountdownState State { get; private set; } = CountdownState.Idle;

    public TimeSpan TotalDuration { get; private set; }

    public DateTimeOffset? DeadlineUtc { get; private set; }

    public string? LastError { get; private set; }

    public event EventHandler? StateChanged;

    public TimeSpan Remaining
    {
        get
        {
            if (State == CountdownState.Finishing)
            {
                return TimeSpan.Zero;
            }

            if ((State == CountdownState.Running || State == CountdownState.Cancelling) && DeadlineUtc is { } deadline)
            {
                var remaining = deadline - _clock.UtcNow;
                if (remaining <= TimeSpan.Zero)
                {
                    return TimeSpan.Zero;
                }

                return remaining > TotalDuration ? TotalDuration : remaining;
            }

            return TimeSpan.Zero;
        }
    }

    public double Progress
    {
        get
        {
            if (State == CountdownState.Finishing)
            {
                return 1.0;
            }

            if ((State == CountdownState.Running || State == CountdownState.Cancelling) && TotalDuration > TimeSpan.Zero)
            {
                var ratio = 1.0 - Remaining.TotalSeconds / TotalDuration.TotalSeconds;
                return Math.Clamp(ratio, 0.0, 1.0);
            }

            return 0.0;
        }
    }

    public async Task<OperationResult> StartAsync(TimeSpan duration, CancellationToken cancellationToken = default)
    {
        if (State != CountdownState.Idle)
        {
            return OperationResult.Fail("已有倒计时正在进行");
        }

        if (!CountdownRules.Validate(duration, out var validationError))
        {
            return OperationResult.Fail(validationError ?? "关机时长无效");
        }

        var invokedAt = _clock.UtcNow;
        LastError = null;
        State = CountdownState.Scheduling;
        RaiseStateChanged();

        ShutdownCommandResult result;
        try
        {
            result = await _shutdownService.ScheduleAsync(duration, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return FailFromScheduling("设置关机计划已取消");
        }
        catch (Exception ex)
        {
            return FailFromScheduling($"设置关机计划失败：{ex.Message}");
        }

        if (!result.Success)
        {
            var message = string.IsNullOrWhiteSpace(result.ErrorMessage)
                ? $"设置关机计划失败（退出码 {result.ExitCode}）"
                : result.ErrorMessage!;
            return FailFromScheduling(message);
        }

        TotalDuration = duration;
        DeadlineUtc = invokedAt + duration;
        LastError = null;
        State = CountdownState.Running;
        RaiseStateChanged();
        return OperationResult.Ok();
    }

    public async Task<OperationResult> CancelAsync(CancellationToken cancellationToken = default)
    {
        if (State == CountdownState.Finishing)
        {
            return OperationResult.Fail("系统正在关机，已无法取消");
        }

        if (State != CountdownState.Running)
        {
            return OperationResult.Fail("当前没有进行中的关机计划");
        }

        State = CountdownState.Cancelling;
        RaiseStateChanged();

        ShutdownCommandResult result;
        try
        {
            result = await _shutdownService.AbortAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return FailFromCancelling("取消关机计划已取消");
        }
        catch (Exception ex)
        {
            return FailFromCancelling($"取消关机计划失败：{ex.Message}");
        }

        if (result.Success || result.ExitCode == WindowsShutdownService.NoShutdownInProgressExitCode)
        {
            var note = result.Success ? null : "系统已无待执行的关机计划";
            ResetToIdle();
            return OperationResult.Ok(note);
        }

        var message = string.IsNullOrWhiteSpace(result.ErrorMessage)
            ? $"取消失败（退出码 {result.ExitCode}），关机计划可能仍在"
            : result.ErrorMessage!;
        return FailFromCancelling(message);
    }

    public void Tick()
    {
        if (State == CountdownState.Running && Remaining <= TimeSpan.Zero)
        {
            State = CountdownState.Finishing;
            RaiseStateChanged();
        }
    }

    public CountdownSnapshot GetSnapshot() =>
        new(State, Remaining, TotalDuration, DeadlineUtc, Progress, LastError);

    private OperationResult FailFromScheduling(string message)
    {
        LastError = message;
        State = CountdownState.Idle;
        DeadlineUtc = null;
        TotalDuration = TimeSpan.Zero;
        RaiseStateChanged();
        return OperationResult.Fail(message);
    }

    private OperationResult FailFromCancelling(string message)
    {
        LastError = message;
        State = CountdownState.Running;
        RaiseStateChanged();
        return OperationResult.Fail(message);
    }

    private void ResetToIdle()
    {
        State = CountdownState.Idle;
        DeadlineUtc = null;
        TotalDuration = TimeSpan.Zero;
        LastError = null;
        RaiseStateChanged();
    }

    private void RaiseStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);
}
