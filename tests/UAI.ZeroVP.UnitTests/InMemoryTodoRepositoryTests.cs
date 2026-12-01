using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.DTO;

namespace UAI.ZeroVP.UnitTests;

/// <summary>
/// Testy paměťového úložiště úkolů – testuje se přímo <see cref="InMemoryTodoRepository"/>,
/// bez mockování. Pokrývá seedování ukázkových dat, CRUD operace a hraniční stavy
/// (neexistující Id, duplicity, filtrování a řazení).
/// </summary>
public sealed class InMemoryTodoRepositoryTests
{
    private static InMemoryTodoRepository CreateEmptyRepository() =>
        new(new InMemoryTodoOptions { SeedSampleData = false });

    private static TodoItem CreateItem(
        string title = "Testovací úkol",
        TodoPriority priority = TodoPriority.Normal,
        bool isCompleted = false,
        DateTimeOffset? createdAtUtc = null,
        string? description = null,
        DateTimeOffset? dueAtUtc = null,
        string? userId = null)
    {
        var created = createdAtUtc ?? DateTimeOffset.UtcNow;

        return new TodoItem
        {
            Id = Guid.NewGuid(),
            Title = title,
            Description = description,
            Priority = priority,
            IsCompleted = isCompleted,
            CreatedAtUtc = created,
            CompletedAtUtc = isCompleted ? created : null,
            DueAtUtc = dueAtUtc,
            UserId = userId,
            UpdatedAtUtc = created
        };
    }

    // --- Seedování ukázkových dat ---------------------------------------------

    private const int SeededItemCount = 18;

    [Fact]
    public async Task Constructor_WithSeedEnabled_InsertsSampleItems()
    {
        var repository = new InMemoryTodoRepository(new InMemoryTodoOptions { SeedSampleData = true });

        Assert.Equal(SeededItemCount, await repository.CountAsync());
    }

    [Fact]
    public async Task Constructor_WithoutOptions_SeedsByDefault()
    {
        var repository = new InMemoryTodoRepository();

        Assert.Equal(SeededItemCount, await repository.CountAsync());
    }

    [Fact]
    public async Task Seed_ContainsDiverseUsersStatesPrioritiesAndDueDates()
    {
        var repository = new InMemoryTodoRepository(new InMemoryTodoOptions { SeedSampleData = true });

        var items = await repository.GetAllAsync();

        Assert.Contains(items, item => item.UserId is null);
        Assert.Equal(
            Enum.GetValues<TodoPriority>().Order(),
            items.Select(item => item.Priority).Distinct().Order());
        Assert.Contains(items, item => item.DueAtUtc is not null);
        Assert.Contains(items, item => item.DueAtUtc is null);

        // Each user has both open and completed tasks, so every filter combination
        // of list_todos (isCompleted + userId) returns a non-empty subset.
        foreach (var userId in new[] { "alice", "bob", "charlie" })
        {
            var all = await repository.GetAllAsync(userId: userId);
            var open = await repository.GetAllAsync(isCompleted: false, userId: userId);
            var completed = await repository.GetAllAsync(isCompleted: true, userId: userId);

            Assert.NotEmpty(open);
            Assert.NotEmpty(completed);
            Assert.Equal(all.Count, open.Count + completed.Count);
            Assert.All(all, item => Assert.Equal(userId, item.UserId));
        }

        Assert.NotEmpty(await repository.GetAllAsync(isCompleted: true));
        Assert.NotEmpty(await repository.GetAllAsync(isCompleted: false));
    }

    [Fact]
    public async Task Seed_EveryItemCanBeLoadedById()
    {
        var repository = new InMemoryTodoRepository(new InMemoryTodoOptions { SeedSampleData = true });

        foreach (var item in await repository.GetAllAsync())
        {
            var loaded = await repository.GetByIdAsync(item.Id);

            Assert.NotNull(loaded);
            Assert.Equal(item.Title, loaded.Title);
            Assert.Equal(item.UserId, loaded.UserId);
        }
    }

    [Fact]
    public async Task Constructor_WithSeedDisabled_StartsEmpty()
    {
        var repository = CreateEmptyRepository();

        Assert.Equal(0, await repository.CountAsync());
        Assert.Empty(await repository.GetAllAsync());
    }

    [Fact]
    public async Task Seed_CompletedItemsHaveCompletionTime_OpenItemsDoNot()
    {
        var repository = new InMemoryTodoRepository(new InMemoryTodoOptions { SeedSampleData = true });

        var items = await repository.GetAllAsync();

        Assert.All(items, item => Assert.Equal(item.IsCompleted, item.CompletedAtUtc is not null));
        Assert.All(items, item => Assert.True(item.CreatedAtUtc <= DateTimeOffset.UtcNow));
    }

    // --- Přidání a čtení --------------------------------------------------------

    [Fact]
    public async Task AddAsync_ThenGetByIdAsync_ReturnsStoredItem()
    {
        var repository = CreateEmptyRepository();
        var item = CreateItem(title: "Napsat testy", priority: TodoPriority.High, description: "xUnit");

        await repository.AddAsync(item);
        var loaded = await repository.GetByIdAsync(item.Id);

        Assert.NotNull(loaded);
        Assert.Equal(item.Id, loaded.Id);
        Assert.Equal("Napsat testy", loaded.Title);
        Assert.Equal("xUnit", loaded.Description);
        Assert.Equal(TodoPriority.High, loaded.Priority);
        Assert.Equal(1, await repository.CountAsync());
    }

    [Fact]
    public async Task AddAsync_WithDuplicateId_ThrowsInvalidOperationException()
    {
        var repository = CreateEmptyRepository();
        var item = CreateItem();
        await repository.AddAsync(item);

        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.AddAsync(item.Clone()));
        Assert.Equal(1, await repository.CountAsync());
    }

    [Fact]
    public async Task AddAsync_WithNull_ThrowsArgumentNullException()
    {
        var repository = CreateEmptyRepository();

        await Assert.ThrowsAsync<ArgumentNullException>(() => repository.AddAsync(null!));
    }

    [Fact]
    public async Task GetByIdAsync_UnknownId_ReturnsNull()
    {
        var repository = CreateEmptyRepository();

        Assert.Null(await repository.GetByIdAsync(Guid.NewGuid()));
    }

    // --- Izolace uloženého stavu (Clone) -----------------------------------------

    [Fact]
    public async Task GetByIdAsync_ReturnsCopy_ChangesDoNotAffectStoredItem()
    {
        var repository = CreateEmptyRepository();
        var item = CreateItem(title: "Původní");
        await repository.AddAsync(item);

        var loaded = await repository.GetByIdAsync(item.Id);
        loaded!.Title = "Změněno mimo repozitář";

        var reloaded = await repository.GetByIdAsync(item.Id);
        Assert.Equal("Původní", reloaded!.Title);
    }

    [Fact]
    public async Task AddAsync_StoresCopy_LaterChangesOfOriginalAreIgnored()
    {
        var repository = CreateEmptyRepository();
        var item = CreateItem(title: "Původní");

        await repository.AddAsync(item);
        item.Title = "Změněno po uložení";

        var loaded = await repository.GetByIdAsync(item.Id);
        Assert.Equal("Původní", loaded!.Title);
    }

    [Fact]
    public async Task GetAllAsync_ReturnsCopies_ChangesDoNotAffectStoredItems()
    {
        var repository = CreateEmptyRepository();
        var item = CreateItem(title: "Původní");
        await repository.AddAsync(item);

        var all = await repository.GetAllAsync();
        all[0].Title = "Změněno";

        Assert.Equal("Původní", (await repository.GetByIdAsync(item.Id))!.Title);
    }

    // --- Filtrování a řazení ------------------------------------------------------

    [Theory]
    [InlineData(null, 3)]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public async Task GetAllAsync_FiltersByCompletionState(bool? isCompleted, int expectedCount)
    {
        var repository = CreateEmptyRepository();
        await repository.AddAsync(CreateItem(title: "Hotový", isCompleted: true));
        await repository.AddAsync(CreateItem(title: "Otevřený 1"));
        await repository.AddAsync(CreateItem(title: "Otevřený 2"));

        var items = await repository.GetAllAsync(isCompleted);

        Assert.Equal(expectedCount, items.Count);
        if (isCompleted is not null)
        {
            Assert.All(items, item => Assert.Equal(isCompleted.Value, item.IsCompleted));
        }
    }

    [Fact]
    public async Task GetAllAsync_OrdersByPriorityDescending_ThenByCreationTime()
    {
        var repository = CreateEmptyRepository();
        var now = DateTimeOffset.UtcNow;

        // Vkládáme záměrně v "nesprávném" pořadí.
        await repository.AddAsync(CreateItem("Low", TodoPriority.Low, createdAtUtc: now.AddHours(-5)));
        await repository.AddAsync(CreateItem("High novější", TodoPriority.High, createdAtUtc: now.AddHours(-1)));
        await repository.AddAsync(CreateItem("Normal", TodoPriority.Normal, createdAtUtc: now.AddHours(-3)));
        await repository.AddAsync(CreateItem("High starší", TodoPriority.High, createdAtUtc: now.AddHours(-2)));

        var titles = (await repository.GetAllAsync()).Select(item => item.Title).ToList();

        Assert.Equal(new[] { "High starší", "High novější", "Normal", "Low" }, titles);
    }

    // --- Overdue tasks -----------------------------------------------------------

    [Fact]
    public async Task GetOverdueAsync_OverdueIncompleteItem_IsIncluded()
    {
        var repository = CreateEmptyRepository();
        var asOfUtc = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var overdueItem = CreateItem(title: "Overdue", dueAtUtc: asOfUtc.AddMinutes(-1));
        await repository.AddAsync(overdueItem);

        var items = await repository.GetOverdueAsync(asOfUtc);

        var item = Assert.Single(items);
        Assert.Equal(overdueItem.Id, item.Id);
    }

    [Fact]
    public async Task GetOverdueAsync_CompletedOverdueItem_IsExcluded()
    {
        var repository = CreateEmptyRepository();
        var asOfUtc = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        await repository.AddAsync(CreateItem(title: "Done", isCompleted: true, dueAtUtc: asOfUtc.AddHours(-1)));

        var items = await repository.GetOverdueAsync(asOfUtc);

        Assert.Empty(items);
    }

    [Fact]
    public async Task GetOverdueAsync_ItemWithoutDueDate_IsExcluded()
    {
        var repository = CreateEmptyRepository();
        var asOfUtc = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        await repository.AddAsync(CreateItem(title: "No due date", dueAtUtc: null));

        var items = await repository.GetOverdueAsync(asOfUtc);

        Assert.Empty(items);
    }

    [Fact]
    public async Task GetOverdueAsync_DueDateEqualToAsOfUtc_IsExcluded()
    {
        var repository = CreateEmptyRepository();
        var asOfUtc = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        await repository.AddAsync(CreateItem(title: "Exact boundary", dueAtUtc: asOfUtc));

        var items = await repository.GetOverdueAsync(asOfUtc);

        Assert.Empty(items);
    }

    [Fact]
    public async Task GetOverdueAsync_FutureDueDate_IsExcluded()
    {
        var repository = CreateEmptyRepository();
        var asOfUtc = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        await repository.AddAsync(CreateItem(title: "Future", dueAtUtc: asOfUtc.AddMinutes(1)));

        var items = await repository.GetOverdueAsync(asOfUtc);

        Assert.Empty(items);
    }

    [Fact]
    public async Task GetOverdueAsync_WithUserId_FiltersCaseInsensitivelyAndTrims()
    {
        var repository = CreateEmptyRepository();
        var asOfUtc = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var aliceItem = CreateItem(title: "Alice", dueAtUtc: asOfUtc.AddHours(-1), userId: "alice");
        await repository.AddAsync(aliceItem);
        await repository.AddAsync(CreateItem(title: "Bob", dueAtUtc: asOfUtc.AddHours(-1), userId: "bob"));
        await repository.AddAsync(CreateItem(title: "Shared", dueAtUtc: asOfUtc.AddHours(-1), userId: null));

        var filtered = await repository.GetOverdueAsync(asOfUtc, "  ALICE  ");
        var allWithWhitespace = await repository.GetOverdueAsync(asOfUtc, "   ");

        var single = Assert.Single(filtered);
        Assert.Equal(aliceItem.Id, single.Id);
        Assert.Equal(3, allWithWhitespace.Count);
    }

    [Fact]
    public async Task GetOverdueAsync_OrdersByPriorityDescending_ThenByCreationTime()
    {
        var repository = CreateEmptyRepository();
        var asOfUtc = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var dueAt = asOfUtc.AddMinutes(-10);

        await repository.AddAsync(CreateItem("Low", TodoPriority.Low, createdAtUtc: asOfUtc.AddHours(-5), dueAtUtc: dueAt));
        await repository.AddAsync(CreateItem("High newer", TodoPriority.High, createdAtUtc: asOfUtc.AddHours(-1), dueAtUtc: dueAt));
        await repository.AddAsync(CreateItem("Normal", TodoPriority.Normal, createdAtUtc: asOfUtc.AddHours(-3), dueAtUtc: dueAt));
        await repository.AddAsync(CreateItem("High older", TodoPriority.High, createdAtUtc: asOfUtc.AddHours(-2), dueAtUtc: dueAt));

        var titles = (await repository.GetOverdueAsync(asOfUtc)).Select(item => item.Title).ToList();

        Assert.Equal(new[] { "High older", "High newer", "Normal", "Low" }, titles);
    }

    [Fact]
    public async Task GetOverdueAsync_ReturnsCopies_ChangesDoNotAffectStoredItems()
    {
        var repository = CreateEmptyRepository();
        var asOfUtc = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var item = CreateItem(title: "Original", dueAtUtc: asOfUtc.AddMinutes(-5));
        await repository.AddAsync(item);

        var overdue = await repository.GetOverdueAsync(asOfUtc);
        overdue[0].Title = "Modified";

        Assert.Equal("Original", (await repository.GetByIdAsync(item.Id))!.Title);
    }

    // --- Aktualizace ---------------------------------------------------------------

    [Fact]
    public async Task UpdateAsync_ExistingItem_ReturnsTrueAndPersistsChanges()
    {
        var repository = CreateEmptyRepository();
        var item = CreateItem(title: "Před");
        await repository.AddAsync(item);

        var toUpdate = (await repository.GetByIdAsync(item.Id))!;
        toUpdate.Title = "Po";
        toUpdate.Priority = TodoPriority.High;

        Assert.True(await repository.UpdateAsync(toUpdate));

        var reloaded = (await repository.GetByIdAsync(item.Id))!;
        Assert.Equal("Po", reloaded.Title);
        Assert.Equal(TodoPriority.High, reloaded.Priority);
    }

    [Fact]
    public async Task UpdateAsync_UnknownItem_ReturnsFalseAndDoesNotInsert()
    {
        var repository = CreateEmptyRepository();

        Assert.False(await repository.UpdateAsync(CreateItem()));
        Assert.Equal(0, await repository.CountAsync());
    }

    // --- Mazání ----------------------------------------------------------------------

    [Fact]
    public async Task DeleteAsync_ExistingItem_ReturnsTrueAndRemovesIt()
    {
        var repository = CreateEmptyRepository();
        var item = CreateItem();
        await repository.AddAsync(item);

        Assert.True(await repository.DeleteAsync(item.Id));
        Assert.Null(await repository.GetByIdAsync(item.Id));
        Assert.Equal(0, await repository.CountAsync());
    }

    [Fact]
    public async Task DeleteAsync_UnknownItem_ReturnsFalse()
    {
        var repository = CreateEmptyRepository();

        Assert.False(await repository.DeleteAsync(Guid.NewGuid()));
    }

    // --- Zrušení operace přes CancellationToken -----------------------------------------

    [Fact]
    public async Task AllOperations_WithCancelledToken_ThrowOperationCanceledException()
    {
        var repository = CreateEmptyRepository();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var token = cts.Token;

        await Assert.ThrowsAsync<OperationCanceledException>(() => repository.GetAllAsync(null, null, token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => repository.GetOverdueAsync(DateTimeOffset.UtcNow, null, token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => repository.GetByIdAsync(Guid.NewGuid(), token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => repository.AddAsync(CreateItem(), token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => repository.UpdateAsync(CreateItem(), token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => repository.DeleteAsync(Guid.NewGuid(), token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => repository.CountAsync(token));
    }
}
