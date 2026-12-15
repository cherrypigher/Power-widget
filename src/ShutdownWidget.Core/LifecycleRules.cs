using System;

namespace ShutdownWidget.Core;

public enum CloseTrigger
{
    TitleBarClose,
    SystemClose,
    TrayExit,
}

public enum CloseDecision
{
    HideToTray,
    ShowExitConfirm,
    Exit,
}

/// <summary>
/// Pure decision table for the close / exit lifecycle.
/// Closing the window (X, Alt+F4, WM_CLOSE) hides to the tray and keeps the countdown running;
/// only the tray "exit" action really exits, and while a countdown is active it asks first.
/// </summary>
public static class CloseActionRules
{
    public static CloseDecision Decide(bool isRunning, CloseTrigger trigger, bool trayAvailable)
    {
        if (trigger == CloseTrigger.TrayExit)
        {
            return isRunning ? CloseDecision.ShowExitConfirm : CloseDecision.Exit;
        }

        if (!trayAvailable)
        {
            return isRunning ? CloseDecision.ShowExitConfirm : CloseDecision.Exit;
        }

        return CloseDecision.HideToTray;
    }
}

/// <summary>
/// Adaptive UI timer policy. Idle mini and hidden-idle states do not tick at all;
/// hidden-running ticks once per second only to refresh the tray text and catch the deadline.
/// </summary>
public static class TickScheduler
{
    public const int MiniActiveIntervalMs = 250;
    public const int HiddenRunningIntervalMs = 1000;
    public const int ExpandedRunningIntervalMs = 1000;

    public static int? NextDelayMs(bool hidden, bool isMini, CountdownState state, DateTime nowLocal)
    {
        if (state == CountdownState.Finishing)
        {
            return null;
        }

        var runningLike = state is CountdownState.Scheduling or CountdownState.Running or CountdownState.Cancelling;
        if (hidden)
        {
            return runningLike ? HiddenRunningIntervalMs : null;
        }

        if (isMini)
        {
            if (state is CountdownState.Running or CountdownState.Cancelling)
            {
                return MiniActiveIntervalMs;
            }

            return state == CountdownState.Scheduling ? MiniActiveIntervalMs : null;
        }

        if (runningLike)
        {
            return ExpandedRunningIntervalMs;
        }

        // Expanded idle: the "预计 HH:mm 关机" preview only changes when the local minute rolls over.
        var msIntoMinute = (int)(nowLocal.Ticks / TimeSpan.TicksPerMillisecond % 60000);
        var wait = 60000 - msIntoMinute + 50;
        return Math.Clamp(wait, 1000, 60000);
    }
}
