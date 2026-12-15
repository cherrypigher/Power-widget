using System;
using System.Globalization;

namespace ShutdownWidget.Core;

public static class CountdownFormat
{
    public static string FormatRemaining(TimeSpan remaining)
    {
        if (remaining <= TimeSpan.Zero)
        {
            return "00:00:00";
        }

        var totalSeconds = (long)Math.Ceiling(remaining.TotalSeconds);
        var hours = totalSeconds / 3600;
        var minutes = totalSeconds % 3600 / 60;
        var seconds = totalSeconds % 60;
        return string.Create(CultureInfo.InvariantCulture, $"{hours:00}:{minutes:00}:{seconds:00}");
    }

    public static string FormatTargetTime(DateTimeOffset deadlineLocal, DateTimeOffset nowLocal)
    {
        var time = deadlineLocal.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (deadlineLocal.Date == nowLocal.Date)
        {
            return $"预计 {time} 关机";
        }

        if (deadlineLocal.Date == nowLocal.Date.AddDays(1))
        {
            return $"预计明天 {time} 关机";
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"预计 {deadlineLocal.Month}月{deadlineLocal.Day}日 {time} 关机");
    }
}
