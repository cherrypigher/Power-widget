using System;

namespace ShutdownWidget.Core;

public enum MiniScene
{
    Idle,
    Active,
}

public static class MiniSceneRules
{
    public static MiniScene SceneFor(CountdownState state)
    {
        return state switch
        {
            CountdownState.Running or CountdownState.Cancelling or CountdownState.Finishing => MiniScene.Active,
            _ => MiniScene.Idle,
        };
    }

    public static bool IsCountdownActive(CountdownState state)
    {
        return SceneFor(state) == MiniScene.Active;
    }

    public static string Tooltip(CountdownState state, TimeSpan remaining)
    {
        return state switch
        {
            CountdownState.Running or CountdownState.Cancelling =>
                "定时关机 · 倒计时 " + CountdownFormat.FormatRemaining(remaining) + " · 点击展开",
            CountdownState.Finishing => "定时关机 · 正在关机 · 点击展开",
            CountdownState.Scheduling => "定时关机 · 正在设置计划 · 点击展开",
            _ => "定时关机 · 待设定 · 点击展开",
        };
    }

    public static double ProgressFraction(CountdownState state, double progressPercent)
    {
        if (!IsCountdownActive(state))
        {
            return 0;
        }

        if (state == CountdownState.Finishing)
        {
            return 1;
        }

        if (double.IsNaN(progressPercent) || progressPercent <= 0)
        {
            return 0;
        }

        return progressPercent >= 100 ? 1 : progressPercent / 100.0;
    }
}
