using System;

namespace ShutdownWidget.Core;

public static class CountdownRules
{
    public const int MinHours = 0;
    public const int MaxHours = 23;
    public const int MinMinutes = 0;
    public const int MaxMinutes = 59;

    public static readonly TimeSpan MinDuration = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan MaxDuration = TimeSpan.FromMinutes(23 * 60 + 59);

    public static bool Validate(TimeSpan duration, out string? error)
    {
        if (duration <= TimeSpan.Zero)
        {
            error = "请设置至少 1 分钟的关机时长";
            return false;
        }

        if (duration < MinDuration)
        {
            error = "关机时长不能少于 1 分钟";
            return false;
        }

        if (duration > MaxDuration)
        {
            error = "关机时长不能超过 23 小时 59 分钟";
            return false;
        }

        if (duration.Ticks % TimeSpan.TicksPerSecond != 0)
        {
            error = "关机时长需为整秒";
            return false;
        }

        error = null;
        return true;
    }

    public static bool TryCompose(int hours, int minutes, out TimeSpan duration, out string? error)
    {
        if (hours < MinHours || hours > MaxHours || minutes < MinMinutes || minutes > MaxMinutes)
        {
            duration = TimeSpan.Zero;
            error = "请输入有效时长（小时 0–23，分钟 0–59）";
            return false;
        }

        duration = TimeSpan.FromHours(hours) + TimeSpan.FromMinutes(minutes);
        if (duration < MinDuration)
        {
            duration = TimeSpan.Zero;
            error = "请设置至少 1 分钟的关机时长";
            return false;
        }

        error = null;
        return true;
    }
}
