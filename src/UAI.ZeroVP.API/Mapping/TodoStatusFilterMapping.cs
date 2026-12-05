using UAI.ZeroVP.Data.Abstractions;

namespace UAI.ZeroVP.API.Mapping;

/// <summary>
/// Maps the optional <c>isCompleted</c> query parameter of the REST API and of the MCP tool
/// <c>list_todos</c> to the explicit <see cref="TodoStatusFilter"/> of the repository.
/// </summary>
public static class TodoStatusFilterMapping
{
    /// <summary>
    /// Maps <c>isCompleted</c>: omitted → <see cref="TodoStatusFilter.All"/>,
    /// <c>true</c> → <see cref="TodoStatusFilter.Completed"/>, <c>false</c> → <see cref="TodoStatusFilter.Open"/>.
    /// </summary>
    /// <param name="isCompleted">Value of the query parameter, <c>null</c> when it was omitted.</param>
    /// <returns>The matching status filter.</returns>
    public static TodoStatusFilter FromIsCompleted(bool? isCompleted) => isCompleted switch
    {
        true => TodoStatusFilter.Completed,
        false => TodoStatusFilter.Open,
        null => TodoStatusFilter.All
    };
}
