using Microsoft.Extensions.Logging.Abstractions;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.DTO.Enums;

namespace UAI.ZeroVP.UnitTests.Data;

/// <summary>
/// Testy paměťového úložiště úkolů – testuje se přímo <see cref="InMemoryTodoRepository"/>,
/// bez mockování. Pokrývá seedování ukázkových dat, CRUD operace a hraniční stavy
/// (neexistující Id, duplicity, filtrování a řazení).
/// </summary>
public sealed class InMemoryTodoRepositoryTests
{
    private static InMemoryTodoRepository CreateRepository(InMemoryTodoOptions options) =>
        new(options, TimeProvider.System, NullLogger<InMemoryTodoRepository>.Instance);

    private static InMemoryTodoRepository CreateEmptyRepository() =>
        CreateRepository(new InMemoryTodoOptions { SeedSampleData = false });

    private static async Task<InMemoryTodoRepository> CreateSeededRepositoryAsync()
    {
        var repository = CreateRepository(new InMemoryTodoOptions { SeedSampleData = true });
        await repository.InitializeAsync();
        return repository;
    }

    private static TodoItem CreateItem(
        string title = "Testovací úkol",
        TodoPriority priority = TodoPriority.Normal,
        bool isCompleted = false,
        DateTimeOffset? createdAtUtc = null,
        string? description = null,
        string userId = "team")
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
            UserId = userId,
            UpdatedAtUtc = created
        };
    }

    // --- Seedování ukázkových dat ---------------------------------------------

    private const int SeededItemCount = 18;

    [Fact]
    public async Task InitializeAsync_WithSeedEnabled_InsertsSampleItems()
    {
        var repository = await CreateSeededRepositoryAsync();

        Assert.Equal(SeededItemCount, await repository.CountAsync());
    }

    [Fact]
    public async Task Constructor_WithSeedEnabled_DoesNotSeedBeforeInitializeAsync()
    {
        var repository = CreateRepository(new InMemoryTodoOptions { SeedSampleData = true });

        Assert.Equal(0, await repository.CountAsync());
    }

    [Fact]
    public async Task InitializeAsync_CalledTwice_SeedsOnlyOnce()
    {
        var repository = await CreateSeededRepositoryAsync();

        await repository.InitializeAsync();

        Assert.Equal(SeededItemCount, await repository.CountAsync());
    }

    [Fact]
    public void Constructor_NullArgument_ThrowsArgumentNullException()
    {
        var options = new InMemoryTodoOptions();
        var logger = NullLogger<InMemoryTodoRepository>.Instance;

        Assert.Equal("options", Assert.Throws<ArgumentNullException>(() => new InMemoryTodoRepository(null!, TimeProvider.System, logger)).ParamName);
        Assert.Equal("timeProvider", Assert.Throws<ArgumentNullException>(() => new InMemoryTodoRepository(options, null!, logger)).ParamName);
        Assert.Equal("logger", Assert.Throws<ArgumentNullException>(() => new InMemoryTodoRepository(options, TimeProvider.System, null!)).ParamName);
    }

    [Fact]
    public async Task Seed_ContainsDiverseUsersStatesPrioritiesAndDueDates()
    {
        var repository = await CreateSeededRepositoryAsync();

        var items = await repository.GetAllAsync();

        // Every seeded task has an owner; the formerly unassigned ones belong to "team".
        Assert.All(items, item => Assert.False(string.IsNullOrWhiteSpace(item.UserId)));
        Assert.Contains(items, item => item.UserId == "team");
        Assert.Equal(
            Enum.GetValues<TodoPriority>().Order(),
            items.Select(item => item.Priority).Distinct().Order());
        Assert.Contains(items, item => item.DueAtUtc is not null);
        Assert.Contains(items, item => item.DueAtUtc is null);

        // Each user has both open and completed tasks, so every filter combination
        // of list_todos (isCompleted + userId) returns a non-empty subset.
        foreach (var userId in new[] { "team", "alice", "bob", "charlie" })
        {
            var all = await repository.GetByUserIdAsync(userId, TodoStatusFilter.All);
            var open = await repository.GetByUserIdAsync(userId, TodoStatusFilter.Open);
            var completed = await repository.GetByUserIdAsync(userId, TodoStatusFilter.Completed);

            Assert.NotEmpty(open);
            Assert.NotEmpty(completed);
            Assert.Equal(all.Count, open.Count + completed.Count);
            Assert.All(all, item => Assert.Equal(userId, item.UserId));
        }

        Assert.NotEmpty(await repository.GetByStatusAsync(TodoStatusFilter.Completed));
        Assert.NotEmpty(await repository.GetByStatusAsync(TodoStatusFilter.Open));
    }

    [Fact]
    public async Task Seed_EveryItemCanBeLoadedById()
    {
        var repository = await CreateSeededRepositoryAsync();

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
        var repository = await CreateSeededRepositoryAsync();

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

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await repository.AddAsync(item.Clone()));
        Assert.Equal(1, await repository.CountAsync());
    }

    [Fact]
    public async Task AddAsync_WithNull_ThrowsArgumentNullException()
    {
        var repository = CreateEmptyRepository();

        await Assert.ThrowsAsync<ArgumentNullException>(async () => await repository.AddAsync(null!));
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

    [Fact]
    public async Task GetAllAsync_ReturnsOpenAndCompletedTasksOfAllUsers()
    {
        var repository = CreateEmptyRepository();
        await repository.AddAsync(CreateItem(title: "Hotový", isCompleted: true, userId: "alice"));
        await repository.AddAsync(CreateItem(title: "Otevřený 1", userId: "bob"));
        await repository.AddAsync(CreateItem(title: "Otevřený 2"));

        Assert.Equal(3, (await repository.GetAllAsync()).Count);
    }

    [Theory]
    [InlineData(TodoStatusFilter.All, 3)]
    [InlineData(TodoStatusFilter.Completed, 1)]
    [InlineData(TodoStatusFilter.Open, 2)]
    public async Task GetByStatusAsync_FiltersByCompletionState(TodoStatusFilter status, int expectedCount)
    {
        var repository = CreateEmptyRepository();
        await repository.AddAsync(CreateItem(title: "Hotový", isCompleted: true));
        await repository.AddAsync(CreateItem(title: "Otevřený 1"));
        await repository.AddAsync(CreateItem(title: "Otevřený 2"));

        var items = await repository.GetByStatusAsync(status);

        Assert.Equal(expectedCount, items.Count);
        if (status == TodoStatusFilter.Completed)
        {
            Assert.All(items, item => Assert.True(item.IsCompleted));
        }
        else if (status == TodoStatusFilter.Open)
        {
            Assert.All(items, item => Assert.False(item.IsCompleted));
        }
    }

    [Theory]
    [InlineData(TodoStatusFilter.All, new[] { "Alice hotový", "Alice otevřený" })]
    [InlineData(TodoStatusFilter.Open, new[] { "Alice otevřený" })]
    [InlineData(TodoStatusFilter.Completed, new[] { "Alice hotový" })]
    public async Task GetByUserIdAsync_ReturnsOnlyTasksOfUserWithStatus(TodoStatusFilter status, string[] expectedTitles)
    {
        var repository = CreateEmptyRepository();
        var now = DateTimeOffset.UtcNow;
        await repository.AddAsync(CreateItem(title: "Alice hotový", isCompleted: true, createdAtUtc: now.AddHours(-2), userId: "alice"));
        await repository.AddAsync(CreateItem(title: "Alice otevřený", createdAtUtc: now.AddHours(-1), userId: "alice"));
        await repository.AddAsync(CreateItem(title: "Bob otevřený", userId: "bob"));

        var titles = (await repository.GetByUserIdAsync("alice", status)).Select(item => item.Title).ToArray();

        Assert.Equal(expectedTitles, titles);
    }

    [Fact]
    public async Task GetByUserIdAsync_ComparesUserIdOrdinally()
    {
        var repository = CreateEmptyRepository();
        await repository.AddAsync(CreateItem(userId: "alice"));

        Assert.Empty(await repository.GetByUserIdAsync("Alice", TodoStatusFilter.All));
        Assert.Empty(await repository.GetByUserIdAsync("alice ", TodoStatusFilter.All));
        Assert.Single(await repository.GetByUserIdAsync("alice", TodoStatusFilter.All));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetByUserIdAsync_MissingUserId_ThrowsArgumentException(string? userId)
    {
        var repository = CreateEmptyRepository();

        await Assert.ThrowsAnyAsync<ArgumentException>(async () => await repository.GetByUserIdAsync(userId!, TodoStatusFilter.All));
    }

    [Fact]
    public async Task GetByStatusAsync_UndefinedStatus_ThrowsArgumentOutOfRangeException()
    {
        var repository = CreateEmptyRepository();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await repository.GetByStatusAsync((TodoStatusFilter)42));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await repository.GetByUserIdAsync("alice", (TodoStatusFilter)42));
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

        await Assert.ThrowsAsync<OperationCanceledException>(async () => await repository.GetAllAsync(token));
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await repository.GetByStatusAsync(TodoStatusFilter.Open, token));
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await repository.GetByUserIdAsync("alice", TodoStatusFilter.All, token));
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await repository.GetByIdAsync(Guid.NewGuid(), token));
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await repository.AddAsync(CreateItem(), token));
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await repository.AddRangeAsync([CreateItem()], token));
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await repository.UpdateAsync(CreateItem(), token));
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await repository.DeleteAsync(Guid.NewGuid(), token));
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await repository.CountAsync(token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => repository.InitializeAsync(token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => repository.SaveToFileAsync(token));
        Assert.Equal(0, await repository.CountAsync());
    }

    // --- Uvolnění prostředků ---------------------------------------------------------

    [Fact]
    public async Task Dispose_ThenFileOperation_ThrowsObjectDisposedException()
    {
        var directory = Path.Combine(Path.GetTempPath(), "UAI.ZeroVP.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            var repository = CreateRepository(new InMemoryTodoOptions
            {
                SeedSampleData = false,
                StorageFilePath = Path.Combine(directory, "todos.json")
            });
            await repository.InitializeAsync();

            repository.Dispose();
            repository.Dispose();

            await Assert.ThrowsAsync<ObjectDisposedException>(async () => await repository.CountAsync());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
