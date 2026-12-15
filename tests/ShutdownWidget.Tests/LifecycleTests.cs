using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ShutdownWidget.Core;

namespace ShutdownWidget.Tests;

internal static class LifecycleTests
{
    public static IEnumerable<(string Name, Func<Task> Body)> All()
    {
        yield return ("43 CloseActionRules hides to tray on X / Alt+F4 for idle and running states", Close_HidesToTray);
        yield return ("44 CloseActionRules only exits via tray exit, asking first while running", Close_TrayExit);
        yield return ("45 TickScheduler stops idle mini/hidden timers and ticks hidden-running once per second", Scheduler_HiddenAndMini);
        yield return ("46 TickScheduler refreshes expanded idle at the next minute boundary", Scheduler_ExpandedIdle);
    }

    private static Task Close_HidesToTray()
    {
        Check.Equal(CloseDecision.HideToTray, CloseActionRules.Decide(false, CloseTrigger.TitleBarClose, true), "X idle hides");
        Check.Equal(CloseDecision.HideToTray, CloseActionRules.Decide(true, CloseTrigger.TitleBarClose, true), "X running hides");
        Check.Equal(CloseDecision.HideToTray, CloseActionRules.Decide(true, CloseTrigger.SystemClose, true), "Alt+F4 running hides");
        Check.Equal(CloseDecision.Exit, CloseActionRules.Decide(false, CloseTrigger.TitleBarClose, false), "no tray idle exits");
        Check.Equal(CloseDecision.ShowExitConfirm, CloseActionRules.Decide(true, CloseTrigger.TitleBarClose, false), "no tray running confirms");
        return Task.CompletedTask;
    }

    private static Task Close_TrayExit()
    {
        Check.Equal(CloseDecision.Exit, CloseActionRules.Decide(false, CloseTrigger.TrayExit, true), "tray exit idle exits");
        Check.Equal(CloseDecision.ShowExitConfirm, CloseActionRules.Decide(true, CloseTrigger.TrayExit, true), "tray exit running confirms");
        Check.Equal(CloseDecision.ShowExitConfirm, CloseActionRules.Decide(true, CloseTrigger.TrayExit, false), "tray exit running confirms without tray flag");
        return Task.CompletedTask;
    }

    private static Task Scheduler_HiddenAndMini()
    {
        var noon = new DateTime(2026, 12, 15, 12, 0, 0);
        Check.True((TickScheduler.NextDelayMs(true, false, CountdownState.Idle, noon)) is null, "hidden idle has no timer");
        Check.True((TickScheduler.NextDelayMs(true, true, CountdownState.Idle, noon)) is null, "hidden mini idle has no timer");
        Check.Equal((int?)1000, TickScheduler.NextDelayMs(true, false, CountdownState.Running, noon), "hidden running ticks 1 s");
        Check.Equal((int?)1000, TickScheduler.NextDelayMs(true, false, CountdownState.Cancelling, noon), "hidden cancelling ticks 1 s");
        Check.True((TickScheduler.NextDelayMs(true, false, CountdownState.Finishing, noon)) is null, "hidden finishing has no timer");

        Check.True((TickScheduler.NextDelayMs(false, true, CountdownState.Idle, noon)) is null, "mini idle has no timer");
        Check.Equal((int?)250, TickScheduler.NextDelayMs(false, true, CountdownState.Running, noon), "mini running ticks 4 Hz");
        Check.Equal((int?)250, TickScheduler.NextDelayMs(false, true, CountdownState.Cancelling, noon), "mini cancelling ticks 4 Hz");
        Check.Equal((int?)250, TickScheduler.NextDelayMs(false, true, CountdownState.Scheduling, noon), "mini scheduling polls briefly");
        Check.True((TickScheduler.NextDelayMs(false, true, CountdownState.Finishing, noon)) is null, "mini finishing has no timer");
        return Task.CompletedTask;
    }

    private static Task Scheduler_ExpandedIdle()
    {
        var atHalfMinute = new DateTime(2026, 12, 15, 12, 0, 30, 0);
        Check.Equal((int?)30050, TickScheduler.NextDelayMs(false, false, CountdownState.Idle, atHalfMinute), "expanded idle waits to next minute + margin");

        var justBeforeMinute = new DateTime(2026, 12, 15, 12, 0, 59, 990);
        Check.Equal((int?)1000, TickScheduler.NextDelayMs(false, false, CountdownState.Idle, justBeforeMinute), "expanded idle clamps to at least 1 s");

        var exactMinute = new DateTime(2026, 12, 15, 12, 1, 0, 0);
        Check.Equal((int?)60000, TickScheduler.NextDelayMs(false, false, CountdownState.Idle, exactMinute), "expanded idle caps at 60 s");

        Check.Equal((int?)1000, TickScheduler.NextDelayMs(false, false, CountdownState.Running, atHalfMinute), "expanded running ticks 1 Hz");
        Check.Equal((int?)1000, TickScheduler.NextDelayMs(false, false, CountdownState.Scheduling, atHalfMinute), "expanded scheduling ticks 1 Hz");
        Check.True((TickScheduler.NextDelayMs(false, false, CountdownState.Finishing, atHalfMinute)) is null, "expanded finishing has no timer");
        return Task.CompletedTask;
    }
}
