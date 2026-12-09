using UAI.ZeroVP.Data.Abstractions;

namespace UAI.ZeroVP.API.Mapping;

/// <summary>
/// Maps the optional <c>isCompleted</c> query parameter of the REST API and of the MCP tool
/// <c>list_todos</c> to the optional <see cref="TodoStatus"/> state of the repository.
/// </summary>
public static class TodoStatusMapping
{
    /// <summary>
    /// Maps <c>isCompleted</c>: omitted → <c>null</c> (no status filter),
    /// <c>true</c> → <see cref="TodoStatus.Closed"/>, <c>false</c> → <see cref="TodoStatus.Open"/>.
    /// </summary>
    /// <param name="isCompleted">Value of the query parameter, or <c>null</c> when omitted.</param>
    /// <returns>The matching <see cref="TodoStatus"/> value, or <c>null</c> when no status filter applies.</returns>
    public static TodoStatus? FromIsCompleted(bool? isCompleted) => isCompleted switch
    {
        true => TodoStatus.Closed,
        false => TodoStatus.Open,
        null => null
    };
}
