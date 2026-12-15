using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ShutdownWidget.Core;

namespace ShutdownWidget.Tests;

internal static class FormattingAndRulesTests
{
    public static IEnumerable<(string Name, Func<Task> Body)> All()
    {
        yield return ("20 FormatRemaining rounds up to whole seconds", FormatRemaining_RoundsUp);
        yield return ("21 FormatRemaining handles zero and negative values", FormatRemaining_HandlesZeroAndNegative);
        yield return ("22 FormatRemaining formats hours and max duration", FormatRemaining_FormatsHours);
        yield return ("23 FormatTargetTime handles same day, next day and later", FormatTargetTime_HandlesDates);
        yield return ("24 Validate enforces 1 min..23h59m and whole seconds", Validate_EnforcesRange);
        yield return ("25 TryCompose validates hours/minutes input", TryCompose_ValidatesInput);
    }

    private static Task FormatRemaining_RoundsUp()
    {
        Check.Equal("00:15:00", CountdownFormat.FormatRemaining(TimeSpan.FromSeconds(900)), "exact 900s");
        Check.Equal("00:15:00", CountdownFormat.FormatRemaining(TimeSpan.FromMilliseconds(899_001)), "899.001s rounds up");
        Check.Equal("00:14:59", CountdownFormat.FormatRemaining(TimeSpan.FromSeconds(899)), "exact 899s");
        Check.Equal("00:01:00", CountdownFormat.FormatRemaining(TimeSpan.FromMilliseconds(59_001)), "59.001s");
        Check.Equal("00:00:01", CountdownFormat.FormatRemaining(TimeSpan.FromMilliseconds(1)), "1ms");
        return Task.CompletedTask;
    }

    private static Task FormatRemaining_HandlesZeroAndNegative()
    {
        Check.Equal("00:00:00", CountdownFormat.FormatRemaining(TimeSpan.Zero), "zero");
        Check.Equal("00:00:00", CountdownFormat.FormatRemaining(TimeSpan.FromSeconds(-5)), "negative");
        return Task.CompletedTask;
    }

    private static Task FormatRemaining_FormatsHours()
    {
        Check.Equal("01:01:01", CountdownFormat.FormatRemaining(TimeSpan.FromSeconds(3661)), "1h1m1s");
        Check.Equal("23:59:00", CountdownFormat.FormatRemaining(TimeSpan.FromMinutes(23 * 60 + 59)), "max duration");
        return Task.CompletedTask;
    }

    private static Task FormatTargetTime_HandlesDates()
    {
        var offset = TimeSpan.FromHours(8);
        var morning = new DateTimeOffset(2026, 12, 15, 22, 0, 0, offset);
        var sameDay = new DateTimeOffset(2026, 12, 15, 23, 30, 0, offset);
        Check.Equal("预计 23:30 关机", CountdownFormat.FormatTargetTime(sameDay, morning), "same day");

        var lateNight = new DateTimeOffset(2026, 12, 15, 23, 50, 0, offset);
        var nextDay = new DateTimeOffset(2026, 12, 16, 0, 15, 0, offset);
        Check.Equal("预计明天 00:15 关机", CountdownFormat.FormatTargetTime(nextDay, lateNight), "next day");

        var later = new DateTimeOffset(2026, 12, 17, 9, 5, 0, offset);
        Check.Equal("预计 12月17日 09:05 关机", CountdownFormat.FormatTargetTime(later, lateNight), "later date");
        return Task.CompletedTask;
    }

    private static Task Validate_EnforcesRange()
    {
        Check.False(CountdownRules.Validate(TimeSpan.FromSeconds(59), out var e1), "59s rejected");
        Check.True(!string.IsNullOrWhiteSpace(e1), "59s has a message");

        Check.False(CountdownRules.Validate(TimeSpan.Zero, out _), "zero rejected");
        Check.False(CountdownRules.Validate(TimeSpan.FromSeconds(-30), out _), "negative rejected");
        Check.False(CountdownRules.Validate(TimeSpan.FromMinutes(23 * 60 + 59) + TimeSpan.FromSeconds(1), out _), "over max rejected");
        Check.False(CountdownRules.Validate(TimeSpan.FromSeconds(90) + TimeSpan.FromMilliseconds(250), out var e2), "fractional seconds rejected");
        Check.True(!string.IsNullOrWhiteSpace(e2), "fractional has a message");

        Check.True(CountdownRules.Validate(TimeSpan.FromMinutes(1), out _), "1 min accepted");
        Check.True(CountdownRules.Validate(TimeSpan.FromSeconds(90), out _), "90s accepted");
        Check.True(CountdownRules.Validate(TimeSpan.FromMinutes(23 * 60 + 59), out _), "max accepted");
        return Task.CompletedTask;
    }

    private static Task TryCompose_ValidatesInput()
    {
        Check.False(CountdownRules.TryCompose(0, 0, out _, out var zeroError), "0h0m rejected");
        Check.True(!string.IsNullOrWhiteSpace(zeroError), "0h0m has a message");
        Check.False(CountdownRules.TryCompose(24, 0, out _, out _), "24h rejected");
        Check.False(CountdownRules.TryCompose(0, 60, out _, out _), "60m rejected");
        Check.False(CountdownRules.TryCompose(-1, 10, out _, out _), "negative hour rejected");

        Check.True(CountdownRules.TryCompose(0, 1, out var oneMinute, out _), "0h1m accepted");
        Check.Equal(TimeSpan.FromMinutes(1), oneMinute, "0h1m duration");
        Check.True(CountdownRules.TryCompose(23, 59, out var max, out _), "23h59m accepted");
        Check.Equal(TimeSpan.FromMinutes(23 * 60 + 59), max, "max duration");
        Check.True(CountdownRules.TryCompose(2, 30, out var twoHalf, out _), "2h30m accepted");
        Check.Equal(TimeSpan.FromMinutes(150), twoHalf, "2h30m duration");
        return Task.CompletedTask;
    }
}
