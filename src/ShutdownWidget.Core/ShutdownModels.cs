using System;

namespace ShutdownWidget.Core;

public enum CountdownState
{
    Idle,
    Scheduling,
    Running,
    Cancelling,
    Finishing,
}

public sealed record OperationResult(bool Success, string? Message)
{
    public static OperationResult Ok(string? message = null) => new(true, message);

    public static OperationResult Fail(string message) => new(false, message);
}

public sealed record CountdownSnapshot(
    CountdownState State,
    TimeSpan Remaining,
    TimeSpan Total,
    DateTimeOffset? DeadlineUtc,
    double Progress,
    string? ErrorMessage);
