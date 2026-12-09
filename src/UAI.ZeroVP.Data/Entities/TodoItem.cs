using UAI.ZeroVP.DTO.Enums;
using UAI.ZeroVP.DTO.Responses;

namespace UAI.ZeroVP.Data.Entities;

/// <summary>
/// Entita úkolu tak, jak ji drží datová vrstva.
/// Oproti <see cref="TodoItemDto"/> obsahuje i interní pole <see cref="UpdatedAtUtc"/>,
/// které se ven z API nikdy neposílá.
/// </summary>
/// <remarks>
/// An immutable <c>record</c> with value equality (properties use <c>init</c> accessors and updates
/// produce a new instance via <c>with</c> expressions). The order in which tasks are returned is defined
/// in one place only, by the repository (<c>InMemoryTodoRepository.ToSortedList</c>).
/// </remarks>
public record TodoItem
{
    /// <summary>Jednoznačný identifikátor úkolu.</summary>
    public required Guid Id { get; init; }

    /// <summary>Krátký název úkolu.</summary>
    public required string Title { get; init; }

    /// <summary>Volitelný podrobnější popis.</summary>
    public string? Description { get; init; }

    /// <summary>Priorita úkolu.</summary>
    public TodoPriority Priority { get; init; } = TodoPriority.Normal;

    /// <summary>Příznak, zda je úkol hotový.</summary>
    public bool IsCompleted { get; init; }

    /// <summary>Okamžik vytvoření (UTC).</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>Okamžik dokončení (UTC), nebo <c>null</c> pokud úkol hotový není.</summary>
    public DateTimeOffset? CompletedAtUtc { get; init; }

    /// <summary>Due date (UTC), or <c>null</c> if the task has no due date.</summary>
    public DateTimeOffset? DueAtUtc { get; init; }

    /// <summary>Identifier of the user who owns the task (required; every task has an owner).</summary>
    public required string UserId { get; init; }

    /// <summary>Interní audit – poslední změna záznamu. Do DTO se nepromítá.</summary>
    public DateTimeOffset UpdatedAtUtc { get; init; }
}
