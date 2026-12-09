using System.Runtime.CompilerServices;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.DTO.Enums;

namespace UAI.ZeroVP.UnitTests.Data;

/// <summary>
/// Tests for the immutable <see cref="TodoItem"/> record: value equality,
/// <c>with</c>-expression copying, <c>init</c>-only properties,
/// and the domain sort order from <see cref="IComparable{T}"/>.
/// </summary>
public sealed class TodoItemTests
{
    private static readonly DateTimeOffset Earlier = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = new(2026, 1, 2, 8, 0, 0, TimeSpan.Zero);

    private static TodoItem CreateItem(
        TodoPriority priority = TodoPriority.Normal,
        DateTimeOffset? createdAtUtc = null,
        Guid? id = null) => new()
    {
        Id = id ?? new Guid("11111111-1111-1111-1111-111111111111"),
        Title = "Úkol",
        Description = "Popis",
        Priority = priority,
        IsCompleted = true,
        CreatedAtUtc = createdAtUtc ?? Earlier,
        CompletedAtUtc = Later,
        DueAtUtc = new DateTimeOffset(2026, 1, 10, 9, 0, 0, TimeSpan.Zero),
        UserId = "jan.novak",
        UpdatedAtUtc = Later
    };

    // --- Equality ---------------------------------------------------------------

    [Fact]
    public void Equals_ItemsWithSameValues_AreEqual()
    {
        var first = CreateItem();
        var second = CreateItem();

        Assert.NotSame(first, second);
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    [Fact]
    public void Equals_ItemsWithDifferentTitle_AreNotEqual()
    {
        var first = CreateItem();
        var second = CreateItem() with { Title = "Jiný úkol" };

        Assert.NotEqual(first, second);
    }

    // --- Immutability & with-expressions ----------------------------------------

    [Fact]
    public void WithExpression_WithoutChanges_PreservesIdAndAllFields()
    {
        var original = CreateItem(priority: TodoPriority.High);

        var copy = original with { };

        Assert.NotSame(original, copy);
        Assert.Equal(original, copy);
        Assert.Equal(original.Id, copy.Id);
        Assert.Equal(original.Title, copy.Title);
        Assert.Equal(original.Description, copy.Description);
        Assert.Equal(TodoPriority.High, copy.Priority);
        Assert.True(copy.IsCompleted);
        Assert.Equal(original.CreatedAtUtc, copy.CreatedAtUtc);
        Assert.Equal(original.CompletedAtUtc, copy.CompletedAtUtc);
        Assert.Equal(original.DueAtUtc, copy.DueAtUtc);
        Assert.Equal("jan.novak", copy.UserId);
        Assert.Equal(original.UpdatedAtUtc, copy.UpdatedAtUtc);
    }

    [Fact]
    public void WithExpression_UpdatingFields_LeavesOriginalUnchanged()
    {
        var original = CreateItem();

        var updated = original with { Title = "Změněno", DueAtUtc = null };

        Assert.Equal("Úkol", original.Title);
        Assert.NotNull(original.DueAtUtc);
        Assert.Equal("Změněno", updated.Title);
        Assert.Null(updated.DueAtUtc);
    }

    [Fact]
    public void TodoItem_PropertiesAreInitOnly_AndDoesNotImplementICloneable()
    {
        Assert.False(typeof(ICloneable).IsAssignableFrom(typeof(TodoItem)));

        foreach (var property in typeof(TodoItem).GetProperties())
        {
            Assert.NotNull(property.SetMethod);
            var modifiers = property.SetMethod.ReturnParameter.GetRequiredCustomModifiers();
            Assert.Contains(typeof(IsExternalInit), modifiers);
        }
    }

    // --- CompareTo --------------------------------------------------------------

    [Fact]
    public void CompareTo_HigherPriority_SortsFirst()
    {
        var high = CreateItem(priority: TodoPriority.High, createdAtUtc: Later);
        var low = CreateItem(priority: TodoPriority.Low, createdAtUtc: Earlier);

        Assert.True(high.CompareTo(low) < 0);
        Assert.True(low.CompareTo(high) > 0);
    }

    [Fact]
    public void CompareTo_SamePriority_EarlierCreatedSortsFirst()
    {
        var earlier = CreateItem(createdAtUtc: Earlier);
        var later = CreateItem(createdAtUtc: Later);

        Assert.True(earlier.CompareTo(later) < 0);
        Assert.True(later.CompareTo(earlier) > 0);
    }

    [Fact]
    public void CompareTo_SamePriorityAndCreatedAt_ReturnsZero()
    {
        var first = CreateItem(id: Guid.NewGuid());
        var second = CreateItem(id: Guid.NewGuid());

        Assert.Equal(0, first.CompareTo(second));
    }

    [Fact]
    public void CompareTo_Null_SortsNullFirst()
    {
        Assert.True(CreateItem().CompareTo(null) > 0);
    }

    [Fact]
    public void Sort_OrdersByPriorityDescendingThenCreatedAtAscending()
    {
        var normalLater = CreateItem(TodoPriority.Normal, Later, Guid.NewGuid());
        var low = CreateItem(TodoPriority.Low, Earlier, Guid.NewGuid());
        var highLater = CreateItem(TodoPriority.High, Later, Guid.NewGuid());
        var normalEarlier = CreateItem(TodoPriority.Normal, Earlier, Guid.NewGuid());
        var highEarlier = CreateItem(TodoPriority.High, Earlier, Guid.NewGuid());
        var items = new List<TodoItem> { normalLater, low, highLater, normalEarlier, highEarlier };

        items.Sort();

        Assert.Equal(
            new[] { highEarlier.Id, highLater.Id, normalEarlier.Id, normalLater.Id, low.Id },
            items.Select(item => item.Id));
    }
}
