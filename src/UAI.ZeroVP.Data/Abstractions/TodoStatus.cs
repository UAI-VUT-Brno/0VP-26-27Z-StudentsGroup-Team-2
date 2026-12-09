namespace UAI.ZeroVP.Data.Abstractions;

/// <summary>
/// Completion state of a task (a discriminated union of mutually exclusive states).
/// </summary>
public enum TodoStatus
{
    /// <summary>Task is open (not completed yet).</summary>
    Open,

    /// <summary>Task is closed (completed).</summary>
    Closed
}
