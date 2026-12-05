using UAI.ZeroVP.DTO.Enums;
using UAI.ZeroVP.DTO.Responses;

namespace UAI.ZeroVP.Data.Entities;

/// <summary>
/// Entita úkolu tak, jak ji drží datová vrstva.
/// Oproti <see cref="TodoItemDto"/> obsahuje i interní pole <see cref="UpdatedAtUtc"/>,
/// které se ven z API nikdy neposílá.
/// </summary>
/// <remarks>
/// A <c>record</c> with value equality. The default sort order (<see cref="CompareTo(TodoItem?)"/>)
/// is <see cref="Priority"/> descending, then <see cref="CreatedAtUtc"/> ascending.
/// C# forbids members named <c>Clone</c> in records (CS8859), so the typed copy is the
/// <see cref="TodoItemExtensions.Clone(TodoItem)"/> extension method and <see cref="ICloneable"/>
/// is implemented explicitly.
/// </remarks>
public record TodoItem : ICloneable, IComparable<TodoItem>
{
    /// <summary>Jednoznačný identifikátor úkolu.</summary>
    public required Guid Id { get; init; }

    /// <summary>Krátký název úkolu.</summary>
    public required string Title { get; set; }

    /// <summary>Volitelný podrobnější popis.</summary>
    public string? Description { get; set; }

    /// <summary>Priorita úkolu.</summary>
    public TodoPriority Priority { get; set; } = TodoPriority.Normal;

    /// <summary>Příznak, zda je úkol hotový.</summary>
    public bool IsCompleted { get; set; }

    /// <summary>Okamžik vytvoření (UTC).</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>Okamžik dokončení (UTC), nebo <c>null</c> pokud úkol hotový není.</summary>
    public DateTimeOffset? CompletedAtUtc { get; set; }

    /// <summary>Due date (UTC), or <c>null</c> if the task has no due date.</summary>
    public DateTimeOffset? DueAtUtc { get; set; }

    /// <summary>Volitelný identifikátor uživatele, kterému úkol patří (zatím bez autentizace), nebo <c>null</c>.</summary>
    public string? UserId { get; set; }

    /// <summary>Interní audit – poslední změna záznamu. Do DTO se nepromítá.</summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>
    /// Returns a copy of the entity as <see cref="object"/>; same as <see cref="TodoItemExtensions.Clone(TodoItem)"/>.
    /// </summary>
    object ICloneable.Clone() => this with { };

    /// <summary>
    /// Compares by the domain sort order: <see cref="Priority"/> descending, then <see cref="CreatedAtUtc"/> ascending.
    /// A <c>null</c> item sorts before any non-null item (the .NET convention).
    /// </summary>
    /// <param name="other">The item to compare with, or <c>null</c>.</param>
    /// <returns>A negative number if this item comes first, zero if both have the same position, otherwise a positive number.</returns>
    public int CompareTo(TodoItem? other)
    {
        if (other is null)
        {
            return 1;
        }

        int byPriority = other.Priority.CompareTo(Priority);
        if (byPriority != 0)
        {
            return byPriority;
        }

        return CreatedAtUtc.CompareTo(other.CreatedAtUtc);
    }
}
