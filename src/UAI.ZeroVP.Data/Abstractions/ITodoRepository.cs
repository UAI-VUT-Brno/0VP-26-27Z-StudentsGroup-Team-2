using System.Text.Json;
using UAI.ZeroVP.Data.Entities;

namespace UAI.ZeroVP.Data.Abstractions;

/// <summary>
/// Contract of the task storage.
/// The methods return <see cref="ValueTask"/>: the in-memory implementation often completes
/// synchronously without allocating a <see cref="Task"/>, while a database or file-backed
/// implementation can still complete asynchronously without changing the API.
/// Every listing is sorted by priority (highest first) and then by creation time.
/// </summary>
public interface ITodoRepository
{
    /// <summary>Returns all tasks of all users.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>All tasks; an empty list when there are none.</returns>
    /// <exception cref="OperationCanceledException">The operation was cancelled via <paramref name="cancellationToken"/>.</exception>
    /// <exception cref="JsonException">The configured storage file contains invalid or corrupted task data.</exception>
    /// <exception cref="IOException">Reading the configured storage file failed.</exception>
    /// <exception cref="TimeoutException">The inter-process storage lock could not be acquired in time.</exception>
    ValueTask<IReadOnlyList<TodoItem>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>Returns the tasks of all users with the given completion status.</summary>
    /// <param name="status">Completion status to filter by.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matching tasks; an empty list when there are none.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="status"/> is not a defined <see cref="TodoStatus"/> value.</exception>
    /// <exception cref="OperationCanceledException">The operation was cancelled via <paramref name="cancellationToken"/>.</exception>
    /// <exception cref="JsonException">The configured storage file contains invalid or corrupted task data.</exception>
    /// <exception cref="IOException">Reading the configured storage file failed.</exception>
    /// <exception cref="TimeoutException">The inter-process storage lock could not be acquired in time.</exception>
    ValueTask<IReadOnlyList<TodoItem>> GetByStatusAsync(TodoStatus status, CancellationToken cancellationToken = default);

    /// <summary>Returns the tasks of one user, optionally filtered by completion status ("My tasks").</summary>
    /// <param name="userId">Identifier of the user; compared exactly (ordinal, case-sensitive).</param>
    /// <param name="status">Optional completion status to filter by; <c>null</c> returns both open and closed tasks of the user.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matching tasks; an empty list when the user has none.</returns>
    /// <exception cref="ArgumentException"><paramref name="userId"/> is <c>null</c>, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="status"/> is provided and is not a defined <see cref="TodoStatus"/> value.</exception>
    /// <exception cref="OperationCanceledException">The operation was cancelled via <paramref name="cancellationToken"/>.</exception>
    /// <exception cref="JsonException">The configured storage file contains invalid or corrupted task data.</exception>
    /// <exception cref="IOException">Reading the configured storage file failed.</exception>
    /// <exception cref="TimeoutException">The inter-process storage lock could not be acquired in time.</exception>
    ValueTask<IReadOnlyList<TodoItem>> GetByUserIdAsync(string userId, TodoStatus? status = null, CancellationToken cancellationToken = default);

    /// <summary>Returns one task by its identifier.</summary>
    /// <param name="id">Identifier of the task.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The task, or <c>null</c> when no task has this id.</returns>
    /// <exception cref="OperationCanceledException">The operation was cancelled via <paramref name="cancellationToken"/>.</exception>
    /// <exception cref="JsonException">The configured storage file contains invalid or corrupted task data.</exception>
    /// <exception cref="IOException">Reading the configured storage file failed.</exception>
    /// <exception cref="TimeoutException">The inter-process storage lock could not be acquired in time.</exception>
    ValueTask<TodoItem?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Stores a new task.</summary>
    /// <param name="item">Task to store.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The stored task.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException"><paramref name="item"/> has an empty <see cref="TodoItem.Id"/>.</exception>
    /// <exception cref="InvalidOperationException">A task with the same id already exists.</exception>
    /// <exception cref="OperationCanceledException">The operation was cancelled via <paramref name="cancellationToken"/>.</exception>
    /// <exception cref="JsonException">The configured storage file contains invalid or corrupted task data.</exception>
    /// <exception cref="IOException">Reading or writing the configured storage file failed.</exception>
    /// <exception cref="TimeoutException">The inter-process storage lock could not be acquired in time.</exception>
    ValueTask<TodoItem> AddAsync(TodoItem item, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores several new tasks at once (e.g. weekly repetitions) and returns them in the input order.
    /// The operation is all-or-nothing: if it fails, none of the tasks is stored.
    /// </summary>
    /// <param name="items">Tasks to store.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The stored tasks in the input order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <c>null</c> or contains a <c>null</c> element.</exception>
    /// <exception cref="ArgumentException">Any task in <paramref name="items"/> has an empty <see cref="TodoItem.Id"/>.</exception>
    /// <exception cref="InvalidOperationException">A task ID is duplicated within <paramref name="items"/> or already exists in storage.</exception>
    /// <exception cref="OperationCanceledException">The operation was cancelled via <paramref name="cancellationToken"/>.</exception>
    /// <exception cref="JsonException">The configured storage file contains invalid or corrupted task data.</exception>
    /// <exception cref="IOException">Reading or writing the configured storage file failed.</exception>
    /// <exception cref="TimeoutException">The inter-process storage lock could not be acquired in time.</exception>
    ValueTask<IReadOnlyList<TodoItem>> AddRangeAsync(IReadOnlyCollection<TodoItem> items, CancellationToken cancellationToken = default);

    /// <summary>Replaces an existing task.</summary>
    /// <param name="item">New state of the task; its id selects the task to replace.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>true</c> when the task was replaced; <c>false</c> when no task has this id.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException"><paramref name="item"/> has an empty <see cref="TodoItem.Id"/>.</exception>
    /// <exception cref="OperationCanceledException">The operation was cancelled via <paramref name="cancellationToken"/>.</exception>
    /// <exception cref="JsonException">The configured storage file contains invalid or corrupted task data.</exception>
    /// <exception cref="IOException">Reading or writing the configured storage file failed.</exception>
    /// <exception cref="TimeoutException">The inter-process storage lock could not be acquired in time.</exception>
    ValueTask<bool> UpdateAsync(TodoItem item, CancellationToken cancellationToken = default);

    /// <summary>Deletes a task.</summary>
    /// <param name="id">Identifier of the task.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>true</c> when the task was deleted; <c>false</c> when no task has this id.</returns>
    /// <exception cref="OperationCanceledException">The operation was cancelled via <paramref name="cancellationToken"/>.</exception>
    /// <exception cref="JsonException">The configured storage file contains invalid or corrupted task data.</exception>
    /// <exception cref="IOException">Reading or writing the configured storage file failed.</exception>
    /// <exception cref="TimeoutException">The inter-process storage lock could not be acquired in time.</exception>
    ValueTask<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Returns the number of stored tasks (used by the diagnostic endpoint).</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of tasks.</returns>
    /// <exception cref="OperationCanceledException">The operation was cancelled via <paramref name="cancellationToken"/>.</exception>
    /// <exception cref="JsonException">The configured storage file contains invalid or corrupted task data.</exception>
    /// <exception cref="IOException">Reading the configured storage file failed.</exception>
    /// <exception cref="TimeoutException">The inter-process storage lock could not be acquired in time.</exception>
    ValueTask<int> CountAsync(CancellationToken cancellationToken = default);
}
