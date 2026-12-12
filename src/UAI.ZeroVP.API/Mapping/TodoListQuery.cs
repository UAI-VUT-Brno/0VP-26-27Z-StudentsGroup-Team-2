using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Entities;

namespace UAI.ZeroVP.API.Mapping;

/// <summary>
/// Picks the <see cref="ITodoRepository"/> listing method for the optional <c>isCompleted</c> and
/// <c>userId</c> filters. Shared by <c>GET /api/todos</c> and the MCP tool <c>list_todos</c>,
/// so both always filter the same way.
/// </summary>
public static class TodoListQuery
{
    /// <summary>
    /// Returns the tasks matching the filters: with a non-blank <paramref name="userId"/> only the tasks
    /// of that user (trimmed), otherwise the tasks of all users; <paramref name="isCompleted"/> is mapped
    /// by <see cref="TodoStatusMapping.FromIsCompleted"/>.
    /// </summary>
    /// <param name="repository">Task storage.</param>
    /// <param name="isCompleted"><c>true</c>/<c>false</c> filter; <c>null</c> means no status filter.</param>
    /// <param name="userId">User whose tasks are returned; <c>null</c> or blank means all users.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matching tasks in the repository order.</returns>
    public static async ValueTask<IReadOnlyList<TodoItem>> ListAsync(
        this ITodoRepository repository,
        bool? isCompleted,
        string? userId,
        CancellationToken cancellationToken)
    {
        TodoStatus? status = TodoStatusMapping.FromIsCompleted(isCompleted);

        if (!string.IsNullOrWhiteSpace(userId))
        {
            return await repository.GetByUserIdAsync(userId.Trim(), status, cancellationToken);
        }

        if (status is null)
        {
            return await repository.GetAllAsync(cancellationToken);
        }

        return await repository.GetByStatusAsync(status.Value, cancellationToken);
    }
}
