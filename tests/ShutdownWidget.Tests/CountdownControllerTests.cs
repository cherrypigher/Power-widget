using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ShutdownWidget.Core;

namespace ShutdownWidget.Tests;

internal static class CountdownControllerTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    public static IEnumerable<(string Name, Func<Task> Body)> All()
    {
        yield return ("01 Start schedules shutdown and enters Running", Start_SchedulesShutdownAndEntersRunning);
        yield return ("02 Start uses invocation time as the deadline anchor", Start_UsesInvocationTime);
        yield return ("03 Start rejects durations outside 1 min..23h59m", Start_RejectsInvalidDurations);
        yield return ("04 Start accepts the exact min and max durations", Start_AcceptsBoundaryDurations);
        yield return ("05 Start rejects a concurrent start while Scheduling", Start_RejectsConcurrentStartWhileScheduling);
        yield return ("06 Start rejects a second start while Running", Start_RejectsSecondStartWhileRunning);
        yield return ("07 Start failure returns to Idle with an error", Start_FailureReturnsToIdle);
        yield return ("08 Start exception returns to Idle with an error", Start_ExceptionReturnsToIdle);
        yield return ("09 Tick recomputes from the deadline after a time jump", Tick_RecomputesAfterTimeJump);
        yield return ("10 Tick clamps remaining when the clock moves backward", Tick_ClampsWhenClockMovesBackward);
        yield return ("11 Tick at the deadline enters Finishing without extra commands", Tick_AtDeadlineEntersFinishing);
        yield return ("12 Tick is idempotent once Finishing", Tick_IsIdempotentInFinishing);
        yield return ("13 Cancel calls abort and returns to Idle", Cancel_CallsAbortAndReturnsToIdle);
        yield return ("14 Cancel treats exit code 1116 as already cancelled", Cancel_Treats1116AsIdle);
        yield return ("15 Cancel failure keeps Running with an error", Cancel_FailureKeepsRunning);
        yield return ("16 Cancel exception keeps Running with an error", Cancel_ExceptionKeepsRunning);
        yield return ("17 Cancel while Idle is rejected without calling abort", Cancel_WhileIdleIsRejected);
        yield return ("18 Progress is half way at half the duration", Progress_IsHalfWayAtHalfDuration);
        yield return ("19 StateChanged events fire in transition order", StateChanged_FiresInOrder);
    }

    private static (CountdownController Controller, FakeClock Clock, FakeShutdownService Service) Create()
    {
        var clock = new FakeClock(Start);
        var service = new FakeShutdownService();
        return (new CountdownController(clock, service), clock, service);
    }

    private static async Task Start_SchedulesShutdownAndEntersRunning()
    {
        var (controller, _, service) = Create();
        var result = await controller.StartAsync(TimeSpan.FromMinutes(30));

        Check.True(result.Success, "start should succeed");
        Check.Equal(CountdownState.Running, controller.State, "state");
        Check.Equal(1, service.ScheduleCalls.Count, "schedule call count");
        Check.Equal(TimeSpan.FromMinutes(30), service.ScheduleCalls[0], "scheduled delay");
        Check.Equal(Start + TimeSpan.FromMinutes(30), controller.DeadlineUtc!.Value, "deadline");
        Check.Equal(0, service.AbortCalls, "abort call count");
        Check.Equal(TimeSpan.FromMinutes(30), controller.GetSnapshot().Remaining, "remaining");
        Check.Null(controller.LastError, "last error");
    }

    private static async Task Start_UsesInvocationTime()
    {
        var (controller, clock, service) = Create();
        service.OnSchedule = _ =>
        {
            clock.Advance(TimeSpan.FromSeconds(2));
            return Task.FromResult(new ShutdownCommandResult(true, 0, null));
        };

        var result = await controller.StartAsync(TimeSpan.FromMinutes(15));

        Check.True(result.Success, "start should succeed");
        Check.Equal(Start + TimeSpan.FromMinutes(15), controller.DeadlineUtc!.Value, "deadline anchored before await");
        Check.Equal(TimeSpan.FromMinutes(15) - TimeSpan.FromSeconds(2), controller.Remaining, "remaining after slow call");
    }

    private static async Task Start_RejectsInvalidDurations()
    {
        var (controller, _, service) = Create();
        TimeSpan[] invalid =
        {
            TimeSpan.Zero,
            TimeSpan.FromSeconds(-1),
            TimeSpan.FromSeconds(59),
            TimeSpan.FromMinutes(23 * 60 + 59) + TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(90) + TimeSpan.FromMilliseconds(500),
        };

        foreach (var duration in invalid)
        {
            var result = await controller.StartAsync(duration);
            Check.False(result.Success, $"duration {duration} should be rejected");
            Check.True(!string.IsNullOrWhiteSpace(result.Message), "rejection should explain why");
            Check.Equal(CountdownState.Idle, controller.State, "state remains Idle");
            Check.Null(controller.DeadlineUtc, "no deadline after rejection");
        }

        Check.Equal(0, service.ScheduleCalls.Count, "service must not be called");
    }

    private static async Task Start_AcceptsBoundaryDurations()
    {
        var (controller, _, service) = Create();
        var min = await controller.StartAsync(TimeSpan.FromMinutes(1));
        Check.True(min.Success, "1 minute should be accepted");
        await controller.CancelAsync();

        var max = await controller.StartAsync(TimeSpan.FromMinutes(23 * 60 + 59));
        Check.True(max.Success, "23h59m should be accepted");
        Check.Equal(2, service.ScheduleCalls.Count, "both starts scheduled");
    }

    private static async Task Start_RejectsConcurrentStartWhileScheduling()
    {
        var (controller, _, service) = Create();
        var gate = new TaskCompletionSource<ShutdownCommandResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.OnSchedule = _ => gate.Task;

        var first = controller.StartAsync(TimeSpan.FromMinutes(10));
        Check.Equal(CountdownState.Scheduling, controller.State, "state while command is in flight");
        var second = await controller.StartAsync(TimeSpan.FromMinutes(20));
        Check.False(second.Success, "second start must be rejected");
        Check.Equal(1, service.ScheduleCalls.Count, "only one schedule command");

        gate.SetResult(new ShutdownCommandResult(true, 0, null));
        var firstResult = await first;
        Check.True(firstResult.Success, "first start succeeds");
        Check.Equal(TimeSpan.FromMinutes(10), controller.TotalDuration, "first duration wins");
    }

    private static async Task Start_RejectsSecondStartWhileRunning()
    {
        var (controller, _, service) = Create();
        await controller.StartAsync(TimeSpan.FromMinutes(10));
        var second = await controller.StartAsync(TimeSpan.FromMinutes(20));

        Check.False(second.Success, "second start must be rejected");
        Check.Equal(1, service.ScheduleCalls.Count, "no duplicate schedule command");
        Check.Equal(CountdownState.Running, controller.State, "still running");
    }

    private static async Task Start_FailureReturnsToIdle()
    {
        var (controller, _, service) = Create();
        service.OnSchedule = _ => Task.FromResult(new ShutdownCommandResult(false, 5, "拒绝访问"));

        var result = await controller.StartAsync(TimeSpan.FromMinutes(10));

        Check.False(result.Success, "start should fail");
        Check.Equal("拒绝访问", result.Message, "failure message propagated");
        Check.Equal(CountdownState.Idle, controller.State, "returns to Idle");
        Check.Null(controller.DeadlineUtc, "no ghost deadline");
        Check.Equal("拒绝访问", controller.LastError, "error is kept for the UI");
        Check.Equal(TimeSpan.Zero, controller.Remaining, "remaining is zero");
    }

    private static async Task Start_ExceptionReturnsToIdle()
    {
        var (controller, _, service) = Create();
        service.OnSchedule = _ => Task.FromException<ShutdownCommandResult>(new InvalidOperationException("boom"));

        var result = await controller.StartAsync(TimeSpan.FromMinutes(10));

        Check.False(result.Success, "start should fail");
        Check.Contains(result.Message ?? string.Empty, "boom", "exception text is surfaced");
        Check.Equal(CountdownState.Idle, controller.State, "returns to Idle");
        Check.Null(controller.DeadlineUtc, "no deadline");
    }

    private static async Task Tick_RecomputesAfterTimeJump()
    {
        var (controller, clock, _) = Create();
        await controller.StartAsync(TimeSpan.FromMinutes(15));

        clock.Advance(TimeSpan.FromSeconds(400));
        controller.Tick();

        Check.Equal(CountdownState.Running, controller.State, "still running");
        Check.Equal(TimeSpan.FromSeconds(500), controller.Remaining, "remaining is deadline based, not tick based");
        Check.Equal(TimeSpan.FromSeconds(500), controller.GetSnapshot().Remaining, "snapshot remaining");
    }

    private static async Task Tick_ClampsWhenClockMovesBackward()
    {
        var (controller, clock, _) = Create();
        await controller.StartAsync(TimeSpan.FromMinutes(10));

        clock.Advance(TimeSpan.FromSeconds(-30));
        controller.Tick();

        Check.Equal(TimeSpan.FromMinutes(10), controller.Remaining, "remaining never exceeds total duration");
        Check.Equal(CountdownState.Running, controller.State, "still running");
    }

    private static async Task Tick_AtDeadlineEntersFinishing()
    {
        var (controller, clock, service) = Create();
        await controller.StartAsync(TimeSpan.FromMinutes(3));

        clock.Advance(TimeSpan.FromMinutes(3));
        controller.Tick();

        Check.Equal(CountdownState.Finishing, controller.State, "state at deadline");
        Check.Equal(TimeSpan.Zero, controller.Remaining, "remaining at deadline");
        Check.Equal(1.0, controller.GetSnapshot().Progress, "progress at deadline");
        Check.Equal(1, service.ScheduleCalls.Count, "no additional schedule command");
        Check.Equal(0, service.AbortCalls, "no abort command");
    }

    private static async Task Tick_IsIdempotentInFinishing()
    {
        var (controller, clock, _) = Create();
        var events = new List<CountdownState>();
        controller.StateChanged += (_, _) => events.Add(controller.State);
        await controller.StartAsync(TimeSpan.FromMinutes(1));
        events.Clear();

        clock.Advance(TimeSpan.FromMinutes(5));
        controller.Tick();
        controller.Tick();

        Check.Equal(CountdownState.Finishing, controller.State, "still Finishing");
        Check.Equal(1, events.Count, "Finishing raised once");
        Check.Equal(CountdownState.Finishing, events[0], "event state");
    }

    private static async Task Cancel_CallsAbortAndReturnsToIdle()
    {
        var (controller, _, service) = Create();
        await controller.StartAsync(TimeSpan.FromMinutes(20));

        var result = await controller.CancelAsync();

        Check.True(result.Success, "cancel should succeed");
        Check.Equal(1, service.AbortCalls, "abort called once");
        Check.Equal(CountdownState.Idle, controller.State, "returns to Idle");
        Check.Null(controller.DeadlineUtc, "deadline cleared");
        Check.Equal(TimeSpan.Zero, controller.Remaining, "remaining cleared");
        Check.Equal(TimeSpan.Zero, controller.TotalDuration, "total cleared");
        Check.Equal(0.0, controller.GetSnapshot().Progress, "progress cleared");
    }

    private static async Task Cancel_Treats1116AsIdle()
    {
        var (controller, _, service) = Create();
        await controller.StartAsync(TimeSpan.FromMinutes(20));
        service.OnAbort = () => Task.FromResult(new ShutdownCommandResult(false, 1116, "没有正在进行的系统关机"));

        var result = await controller.CancelAsync();

        Check.True(result.Success, "1116 means nothing is scheduled anymore");
        Check.Equal(CountdownState.Idle, controller.State, "returns to Idle");
        Check.Null(controller.LastError, "no error shown for 1116");
        Check.Null(controller.DeadlineUtc, "deadline cleared");
    }

    private static async Task Cancel_FailureKeepsRunning()
    {
        var (controller, _, service) = Create();
        await controller.StartAsync(TimeSpan.FromMinutes(20));
        service.OnAbort = () => Task.FromResult(new ShutdownCommandResult(false, 5, "取消失败"));

        var result = await controller.CancelAsync();

        Check.False(result.Success, "cancel failed");
        Check.Equal(CountdownState.Running, controller.State, "stays Running because the plan may still exist");
        Check.Equal("取消失败", controller.LastError, "error kept");
        Check.NotNull(controller.DeadlineUtc, "deadline kept");
    }

    private static async Task Cancel_ExceptionKeepsRunning()
    {
        var (controller, _, service) = Create();
        await controller.StartAsync(TimeSpan.FromMinutes(20));
        service.OnAbort = () => Task.FromException<ShutdownCommandResult>(new InvalidOperationException("abort blew up"));

        var result = await controller.CancelAsync();

        Check.False(result.Success, "cancel failed");
        Check.Contains(result.Message ?? string.Empty, "abort blew up", "exception text surfaced");
        Check.Equal(CountdownState.Running, controller.State, "stays Running");
        Check.NotNull(controller.DeadlineUtc, "deadline kept");
    }

    private static async Task Cancel_WhileIdleIsRejected()
    {
        var (controller, _, service) = Create();

        var result = await controller.CancelAsync();

        Check.False(result.Success, "cancel while idle should fail");
        Check.Equal(0, service.AbortCalls, "abort must not be called");
        Check.Equal(CountdownState.Idle, controller.State, "stays Idle");
    }

    private static async Task Progress_IsHalfWayAtHalfDuration()
    {
        var (controller, clock, _) = Create();
        await controller.StartAsync(TimeSpan.FromMinutes(30));

        clock.Advance(TimeSpan.FromMinutes(15));
        controller.Tick();

        Check.Near(0.5, controller.Progress, 0.0001, "half progress");
        Check.Near(0.5, controller.GetSnapshot().Progress, 0.0001, "snapshot half progress");
    }

    private static async Task StateChanged_FiresInOrder()
    {
        var (controller, _, service) = Create();
        var events = new List<CountdownState>();
        controller.StateChanged += (_, _) => events.Add(controller.State);

        await controller.StartAsync(TimeSpan.FromMinutes(5));
        await controller.CancelAsync();

        Check.SequenceEqual(
            new[] { CountdownState.Scheduling, CountdownState.Running, CountdownState.Cancelling, CountdownState.Idle },
            events,
            "state change sequence");
        Check.Equal(1, service.ScheduleCalls.Count, "one schedule");
        Check.Equal(1, service.AbortCalls, "one abort");
    }
}
