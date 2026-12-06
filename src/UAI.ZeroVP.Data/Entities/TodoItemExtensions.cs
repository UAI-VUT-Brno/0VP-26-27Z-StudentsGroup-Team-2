namespace UAI.ZeroVP.Data.Entities;

/// <summary>Extension methods for <see cref="TodoItem"/>.</summary>
public static class TodoItemExtensions
{
    /// <summary>
    /// Vytvoří kopii entity. In-memory repozitář ji používá proto,
    /// aby volající nemohl omylem změnit uložený stav mimo repozitář
    /// (u databázového úložiště tuto roli plní mapování na řádky tabulky).
    /// </summary>
    /// <remarks>
    /// Implemented as an extension method because records cannot declare a member named <c>Clone</c> (CS8859).
    /// <c>with { }</c> copies every property, including <see cref="TodoItem.Id"/>; all properties are
    /// value types or immutable strings, so the copy shares no mutable state with the original.
    /// </remarks>
    /// <param name="item">The entity to copy.</param>
    /// <returns>A new <see cref="TodoItem"/> equal to <paramref name="item"/>.</returns>
    public static TodoItem Clone(this TodoItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item with { };
    }
}
