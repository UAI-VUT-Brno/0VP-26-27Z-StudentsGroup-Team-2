namespace UAI.ZeroVP.Data.Abstractions;

/// <summary>
/// Completion status a task list is filtered by. Replaces the tri-state <c>bool?</c>
/// filter inside the repository contract, so every value has one explicit meaning.
/// </summary>
public enum TodoStatusFilter
{
    /// <summary>Open and completed tasks.</summary>
    All,

    /// <summary>Only tasks that are not completed yet.</summary>
    Open,

    /// <summary>Only completed tasks.</summary>
    Completed
}
