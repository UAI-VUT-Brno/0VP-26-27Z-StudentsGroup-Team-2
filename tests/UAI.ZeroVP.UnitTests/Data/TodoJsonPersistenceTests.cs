using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.DependencyInjection;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.DTO.Enums;

namespace UAI.ZeroVP.UnitTests.Data;

/// <summary>
/// Tests for the write-through JSON file persistence of <see cref="InMemoryTodoRepository"/>
/// (<see cref="InMemoryTodoOptions.StorageFilePath"/>): startup in <see cref="InMemoryTodoRepository.InitializeAsync"/>,
/// writing every change immediately, several instances sharing one file, and the application lifetime
/// through <see cref="TodoStorageHostedService"/>.
/// Every test works in its own temporary directory, which is deleted afterwards.
/// </summary>
public sealed class TodoJsonPersistenceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 25, 8, 0, 0, TimeSpan.Zero);

    /// <summary>Number of sample tasks inserted by <c>InMemoryTodoRepository.Seed</c>.</summary>
    private const int SeededItemCount = 18;

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "UAI.ZeroVP.Tests", Guid.NewGuid().ToString("N"));
    private readonly Mock<ILogger<InMemoryTodoRepository>> _loggerMock = new();
    private readonly List<InMemoryTodoRepository> _repositories = [];

    private string StorageFilePath => Path.Combine(_directory, "data", "todos.json");

    public void Dispose()
    {
        foreach (var repository in _repositories)
        {
            repository.Dispose();
        }

        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private InMemoryTodoRepository CreateRepository(bool seedSampleData = false, string? storageFilePath = null)
    {
        var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = seedSampleData, StorageFilePath = storageFilePath ?? StorageFilePath },
            TimeProvider.System,
            _loggerMock.Object);
        _repositories.Add(repository);
        return repository;
    }

    private async Task<InMemoryTodoRepository> CreateInitializedRepositoryAsync(bool seedSampleData = false)
    {
        var repository = CreateRepository(seedSampleData);
        await repository.InitializeAsync();
        return repository;
    }

    private void WriteStorageFile(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StorageFilePath)!);
        File.WriteAllText(StorageFilePath, content);
    }

    /// <summary>Number of tasks in the storage file, read directly from the disk.</summary>
    private int CountTasksInFile()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(StorageFilePath));
        return document.RootElement.GetArrayLength();
    }

    private string[] TemporaryFiles() => Directory.GetFiles(Path.GetDirectoryName(StorageFilePath)!, "*.tmp");

    private static TodoItem CreateItem(string title, bool isCompleted = false, DateTimeOffset? dueAtUtc = null) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        Description = $"{title} description",
        Priority = TodoPriority.High,
        IsCompleted = isCompleted,
        CreatedAtUtc = Now,
        CompletedAtUtc = isCompleted ? Now.AddHours(1) : null,
        DueAtUtc = dueAtUtc,
        UserId = "alice",
        UpdatedAtUtc = Now.AddHours(2)
    };

    private void VerifyLogged(LogLevel level, Times times) =>
        _loggerMock.Verify(
            logger => logger.Log(
                level,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            times);

    // --- Configuration --------------------------------------------------------

    [Fact]
    public void Options_StorageFilePath_IsNullByDefault()
    {
        Assert.Null(new InMemoryTodoOptions().StorageFilePath);
    }

    [Fact]
    public async Task WithoutStorageFilePath_NoFileIsWritten()
    {
        var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = true },
            TimeProvider.System,
            NullLogger<InMemoryTodoRepository>.Instance);
        _repositories.Add(repository);

        await repository.InitializeAsync();
        await repository.AddAsync(CreateItem("Only in memory"));
        await repository.SaveToFileAsync();

        Assert.Equal(SeededItemCount + 1, await repository.CountAsync());
        Assert.False(Directory.Exists(_directory));
    }

    // --- Startup (InitializeAsync) --------------------------------------------

    [Fact]
    public void Constructor_DoesNotTouchTheDisk()
    {
        WriteStorageFile("{ this is not json");

        CreateRepository(seedSampleData: true);

        Assert.Equal("{ this is not json", File.ReadAllText(StorageFilePath));
        VerifyLogged(LogLevel.Error, Times.Never());
    }

    [Theory]
    [InlineData(true, SeededItemCount)]
    [InlineData(false, 0)]
    public async Task InitializeAsync_MissingFile_StartsFromScratch_AndWritesInitialFile(bool seedSampleData, int expectedCount)
    {
        var repository = await CreateInitializedRepositoryAsync(seedSampleData);

        Assert.Equal(expectedCount, await repository.CountAsync());
        Assert.Equal(expectedCount, CountTasksInFile());
        VerifyLogged(LogLevel.Error, Times.Never());
    }

    [Fact]
    public async Task InitializeAsync_ValidFile_LoadsOnlyTasksFromFile_WithoutSeeding()
    {
        var first = await CreateInitializedRepositoryAsync();
        await first.AddAsync(CreateItem("Only task"));

        var second = await CreateInitializedRepositoryAsync(seedSampleData: true);

        var loaded = Assert.Single(await second.GetAllAsync());
        Assert.Equal("Only task", loaded.Title);
    }

    [Fact]
    public async Task InitializeAsync_FileWithEmptyList_StartsEmpty_WithoutSeeding()
    {
        WriteStorageFile("[]");

        var repository = await CreateInitializedRepositoryAsync(seedSampleData: true);

        Assert.Equal(0, await repository.CountAsync());
    }

    [Theory]
    [InlineData("{ this is not json")]
    [InlineData("")]
    [InlineData("{\"title\": \"an object instead of a list\"}")]
    [InlineData("[{\"title\": \"missing required id and createdAtUtc\"}]")]
    [InlineData("null")]
    [InlineData("[null]")]
    public async Task InitializeAsync_CorruptedOrInvalidFile_ThrowsJsonException_AndLeavesFileUntouched(string content)
    {
        WriteStorageFile(content);

        var repository = CreateRepository(seedSampleData: true);

        await Assert.ThrowsAsync<JsonException>(() => repository.InitializeAsync());
        Assert.Equal(content, File.ReadAllText(StorageFilePath));
        await Assert.ThrowsAsync<JsonException>(async () => await repository.CountAsync());
    }

    [Theory]
    [InlineData("""[{"id":"11111111-1111-1111-1111-111111111111","title":"No userId","priority":"Normal","isCompleted":false,"createdAtUtc":"2026-10-20T08:00:00Z"}]""")]
    [InlineData("""[{"id":"11111111-1111-1111-1111-111111111111","title":"Null userId","priority":"Normal","isCompleted":false,"createdAtUtc":"2026-10-20T08:00:00Z","userId":null}]""")]
    [InlineData("""[{"id":"11111111-1111-1111-1111-111111111111","title":"Blank userId","priority":"Normal","isCompleted":false,"createdAtUtc":"2026-10-20T08:00:00Z","userId":"   "}]""")]
    public async Task InitializeAsync_FileWithMissingNullOrBlankUserId_ThrowsJsonException_AndLeavesFileUntouched(string content)
    {
        WriteStorageFile(content);

        var repository = CreateRepository(seedSampleData: true);

        await Assert.ThrowsAsync<JsonException>(() => repository.InitializeAsync());
        Assert.Equal(content, File.ReadAllText(StorageFilePath));
    }

    [Fact]
    public async Task InitializeAsync_FileWithBlankTitle_ThrowsJsonException_AndLeavesFileUntouched()
    {
        const string content = """[{"id":"11111111-1111-1111-1111-111111111111","title":"   ","priority":"Normal","isCompleted":false,"createdAtUtc":"2026-10-20T08:00:00Z","userId":"alice"}]""";
        WriteStorageFile(content);

        var repository = CreateRepository(seedSampleData: true);

        await Assert.ThrowsAsync<JsonException>(() => repository.InitializeAsync());
        Assert.Equal(content, File.ReadAllText(StorageFilePath));
    }

    [Fact]
    public async Task InitializeAsync_FileWithEmptyGuid_ThrowsJsonException_AndLeavesFileUntouched()
    {
        const string content = """
            [
              {
                "id": "00000000-0000-0000-0000-000000000000",
                "title": "Empty ID task",
                "priority": "Normal",
                "isCompleted": false,
                "createdAtUtc": "2026-10-20T08:00:00Z",
                "userId": "alice"
              }
            ]
            """;
        WriteStorageFile(content);

        var repository = CreateRepository();

        await Assert.ThrowsAsync<JsonException>(() => repository.InitializeAsync());
        Assert.Equal(content, File.ReadAllText(StorageFilePath));
    }

    [Fact]
    public async Task InitializeAsync_FileWithDuplicateGuid_ThrowsJsonException_AndLeavesFileUntouched()
    {
        var duplicateId = Guid.NewGuid();
        var content = $$"""
            [
              {
                "id": "{{duplicateId}}",
                "title": "First task",
                "priority": "Normal",
                "isCompleted": false,
                "createdAtUtc": "2026-10-20T08:00:00Z",
                "userId": "alice"
              },
              {
                "id": "{{duplicateId}}",
                "title": "Duplicate ID task",
                "priority": "High",
                "isCompleted": false,
                "createdAtUtc": "2026-10-20T09:00:00Z",
                "userId": "bob"
              }
            ]
            """;
        WriteStorageFile(content);

        var repository = CreateRepository();

        await Assert.ThrowsAsync<JsonException>(() => repository.InitializeAsync());
        Assert.Equal(content, File.ReadAllText(StorageFilePath));
    }

    [Fact]
    public async Task InitializeAsync_DirectoryCannotBeCreated_ThrowsInvalidOperationException()
    {
        // A file stands where the storage directory should be, so the directory cannot be created.
        Directory.CreateDirectory(_directory);
        var blocker = Path.Combine(_directory, "blocker");
        File.WriteAllText(blocker, "not a directory");
        var repository = CreateRepository(storageFilePath: Path.Combine(blocker, "todos.json"));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => repository.InitializeAsync());

        Assert.Contains("not writable", exception.Message);
    }

    [Fact]
    public async Task InitializeAsync_ReadOnlyDirectory_ThrowsInvalidOperationException()
    {
        if (OperatingSystem.IsWindows())
        {
            // Unix file permissions are not available on Windows; the test above covers the same path there.
            return;
        }

        var directory = Path.GetDirectoryName(StorageFilePath)!;
        Directory.CreateDirectory(directory);
        File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            var repository = CreateRepository();

            await Assert.ThrowsAsync<InvalidOperationException>(() => repository.InitializeAsync());
            Assert.False(File.Exists(StorageFilePath));
        }
        finally
        {
            File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    // --- Write-through ----------------------------------------------------------

    [Fact]
    public async Task AddAsync_WritesFileImmediately_AndNewInstanceLoadsAllFields()
    {
        var first = await CreateInitializedRepositoryAsync();
        var open = CreateItem("Open task", dueAtUtc: Now.AddDays(7));
        var done = CreateItem("Done task", isCompleted: true);

        await first.AddAsync(open);
        await first.AddAsync(done);

        Assert.Equal(2, CountTasksInFile());
        var second = await CreateInitializedRepositoryAsync();
        foreach (var expected in new[] { open, done })
        {
            var loaded = await second.GetByIdAsync(expected.Id);
            Assert.NotNull(loaded);
            Assert.Equal(expected.Title, loaded.Title);
            Assert.Equal(expected.Description, loaded.Description);
            Assert.Equal(expected.Priority, loaded.Priority);
            Assert.Equal(expected.IsCompleted, loaded.IsCompleted);
            Assert.Equal(expected.CreatedAtUtc, loaded.CreatedAtUtc);
            Assert.Equal(expected.CompletedAtUtc, loaded.CompletedAtUtc);
            Assert.Equal(expected.DueAtUtc, loaded.DueAtUtc);
            Assert.Equal(expected.UserId, loaded.UserId);
            Assert.Equal(expected.UpdatedAtUtc, loaded.UpdatedAtUtc);
        }
    }

    [Fact]
    public async Task UpdateDeleteAndAddRange_AreWrittenImmediately()
    {
        var first = await CreateInitializedRepositoryAsync(seedSampleData: true);
        var all = await first.GetAllAsync();
        var changed = all[0] with { Title = "Changed title" };

        await first.UpdateAsync(changed);
        await first.DeleteAsync(all[1].Id);
        await first.AddRangeAsync([CreateItem("Week 1"), CreateItem("Week 2")]);

        var second = await CreateInitializedRepositoryAsync();
        Assert.Equal(all.Count + 1, await second.CountAsync());
        Assert.Equal("Changed title", (await second.GetByIdAsync(changed.Id))!.Title);
        Assert.Null(await second.GetByIdAsync(all[1].Id));
        Assert.Empty(TemporaryFiles());
    }

    [Fact]
    public async Task FailedMutation_DoesNotChangeTheFile()
    {
        var repository = await CreateInitializedRepositoryAsync();
        var item = CreateItem("Original");
        await repository.AddAsync(item);
        var before = File.ReadAllText(StorageFilePath);

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await repository.AddAsync(item));
        Assert.False(await repository.DeleteAsync(Guid.NewGuid()));
        Assert.False(await repository.UpdateAsync(CreateItem("Unknown")));

        Assert.Equal(before, File.ReadAllText(StorageFilePath));
        Assert.Equal(1, await repository.CountAsync());
    }

    [Theory]
    [InlineData("add")]
    [InlineData("addRange")]
    [InlineData("update")]
    [InlineData("delete")]
    public async Task FailedDiskWrite_LeavesTasksInMemoryUnchanged(string operation)
    {
        var repository = await CreateInitializedRepositoryAsync();
        var kept = CreateItem("Kept");
        await repository.AddAsync(kept);

        // Without the storage file the tasks in memory are used as they are (no reload), and a directory
        // standing where the temporary file should be created makes the next write fail.
        File.Delete(StorageFilePath);
        var blocker = Directory.CreateDirectory($"{StorageFilePath}.tmp");

        Func<Task> write = operation switch
        {
            "add" => async () => await repository.AddAsync(CreateItem("Lost")),
            "addRange" => async () => await repository.AddRangeAsync([CreateItem("Lost 1"), CreateItem("Lost 2")]),
            "update" => async () => await repository.UpdateAsync(kept with { Title = "Lost change" }),
            "delete" => async () => await repository.DeleteAsync(kept.Id),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };

        var exception = await Assert.ThrowsAnyAsync<Exception>(write);
        Assert.True(exception is UnauthorizedAccessException or IOException, $"Unexpected {exception.GetType()}.");

        blocker.Delete();
        var remaining = Assert.Single(await repository.GetAllAsync());
        Assert.Equal(kept, remaining);

        await repository.SaveToFileAsync();
        Assert.Equal(1, CountTasksInFile());
    }

    [Fact]
    public async Task WrittenFile_IsReadableJson_WithEnumsAsStrings()
    {
        var repository = await CreateInitializedRepositoryAsync();

        await repository.AddAsync(CreateItem("Readable"));

        using var document = JsonDocument.Parse(File.ReadAllText(StorageFilePath));
        var item = Assert.Single(document.RootElement.EnumerateArray());
        Assert.Equal("Readable", item.GetProperty("title").GetString());
        Assert.Equal("High", item.GetProperty("priority").GetString());
    }

    // --- Several instances sharing one file -------------------------------------

    [Fact]
    public async Task TwoInstances_SeeEachOthersChanges()
    {
        var first = await CreateInitializedRepositoryAsync(seedSampleData: true);
        var second = await CreateInitializedRepositoryAsync(seedSampleData: true);
        var added = CreateItem("Added by the first instance");

        await first.AddAsync(added);
        Assert.Equal(added.Title, (await second.GetByIdAsync(added.Id))!.Title);

        var changed = (await second.GetByIdAsync(added.Id))! with { Title = "Changed by the second instance" };
        await second.UpdateAsync(changed);
        Assert.Equal(changed.Title, (await first.GetByIdAsync(added.Id))!.Title);

        Assert.True(await second.DeleteAsync(added.Id));
        Assert.Null(await first.GetByIdAsync(added.Id));
        Assert.Equal(SeededItemCount, await first.CountAsync());
        Assert.Equal(SeededItemCount, CountTasksInFile());
    }

    [Fact]
    public async Task TwoInstances_WritingInParallel_LoseNoTask()
    {
        const int tasksPerInstance = 20;
        var first = await CreateInitializedRepositoryAsync();
        var second = await CreateInitializedRepositoryAsync();

        await Task.WhenAll(
            Task.Run(async () =>
            {
                for (var i = 0; i < tasksPerInstance; i++)
                {
                    await first.AddAsync(CreateItem($"First {i}"));
                }
            }),
            Task.Run(async () =>
            {
                for (var i = 0; i < tasksPerInstance; i++)
                {
                    await second.AddAsync(CreateItem($"Second {i}"));
                }
            }));

        Assert.Equal(2 * tasksPerInstance, CountTasksInFile());
        Assert.Equal(2 * tasksPerInstance, await first.CountAsync());
        Assert.Equal(2 * tasksPerInstance, await second.CountAsync());
        Assert.Empty(TemporaryFiles());
    }

    [Fact]
    public async Task SaveToFileAsync_DoesNotOverwriteNewerChangesOfAnotherInstance()
    {
        var first = await CreateInitializedRepositoryAsync(seedSampleData: true);
        var second = await CreateInitializedRepositoryAsync();
        var added = CreateItem("Added after the first instance last read the file");
        await second.AddAsync(added);

        await first.SaveToFileAsync();

        var third = await CreateInitializedRepositoryAsync();
        Assert.NotNull(await third.GetByIdAsync(added.Id));
        Assert.Equal(SeededItemCount + 1, await third.CountAsync());
    }

    [Fact]
    public async Task FileDeletedWhileRunning_KeepsTasks_AndSaveToFileAsyncWritesThemBack()
    {
        var repository = await CreateInitializedRepositoryAsync(seedSampleData: true);
        File.Delete(StorageFilePath);

        Assert.Equal(SeededItemCount, await repository.CountAsync());
        await repository.SaveToFileAsync();

        Assert.Equal(SeededItemCount, CountTasksInFile());
        // Logged by the read and again by SaveToFileAsync, which reads the file before deciding to write.
        VerifyLogged(LogLevel.Warning, Times.Exactly(2));
    }

    [Fact]
    public async Task SaveToFileAsync_AfterFileWasDeletedAndRecreatedByAnotherInstance_KeepsItsChanges()
    {
        var first = await CreateInitializedRepositoryAsync(seedSampleData: true);
        var second = await CreateInitializedRepositoryAsync();
        File.Delete(StorageFilePath);

        // The first instance notices the missing file and marks its tasks as unsaved.
        Assert.Equal(SeededItemCount, await first.CountAsync());

        // The second instance recreates the file and writes twice.
        var addedFirst = CreateItem("Added after the file was deleted");
        var addedSecond = CreateItem("Added after the file was recreated");
        await second.AddAsync(addedFirst);
        await second.AddAsync(addedSecond);

        await first.SaveToFileAsync();

        var third = await CreateInitializedRepositoryAsync();
        Assert.NotNull(await third.GetByIdAsync(addedFirst.Id));
        Assert.NotNull(await third.GetByIdAsync(addedSecond.Id));
        Assert.Equal(SeededItemCount + 2, await third.CountAsync());
    }

    [Fact]
    public async Task Operation_WaitsWhileAnotherProcessHoldsTheLockFile()
    {
        var repository = await CreateInitializedRepositoryAsync(seedSampleData: true);

        Task<int> count;
        using (new FileStream($"{StorageFilePath}.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            count = repository.CountAsync().AsTask();
            await Task.Delay(TimeSpan.FromMilliseconds(200));
            Assert.False(count.IsCompleted);
        }

        Assert.Equal(SeededItemCount, await count);
    }

    [Fact]
    public async Task Operation_WaitingForTheLockFile_CanBeCancelled()
    {
        var repository = await CreateInitializedRepositoryAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        using (new FileStream($"{StorageFilePath}.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await repository.AddAsync(CreateItem("Cancelled"), cts.Token));
        }

        Assert.Equal(0, await repository.CountAsync());
    }

    // --- Application lifetime (integration) -----------------------------------

    private IHost BuildHost(bool seedSampleData = false, string? storageFilePath = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddInMemoryTodoData(options =>
        {
            options.SeedSampleData = seedSampleData;
            options.StorageFilePath = storageFilePath ?? StorageFilePath;
        });
        return builder.Build();
    }

    [Fact]
    public async Task Host_ChangesSurviveRestart_EvenWithoutGracefulStop()
    {
        var task = CreateItem("Survives a killed process", dueAtUtc: Now.AddDays(7));

        using (var host = BuildHost(seedSampleData: true))
        {
            await host.StartAsync();
            await host.Services.GetRequiredService<ITodoRepository>().AddAsync(task);
            // No StopAsync: the process is "killed", nothing is saved on shutdown.
        }

        using (var host = BuildHost(seedSampleData: true))
        {
            await host.StartAsync();
            var repository = host.Services.GetRequiredService<ITodoRepository>();

            Assert.Equal(SeededItemCount + 1, await repository.CountAsync());
            Assert.Equal(task.DueAtUtc, (await repository.GetByIdAsync(task.Id))!.DueAtUtc);

            await host.StopAsync();
        }
    }

    [Fact]
    public async Task Host_UnwritableStorageDirectory_FailsToStart()
    {
        Directory.CreateDirectory(_directory);
        var blocker = Path.Combine(_directory, "blocker");
        File.WriteAllText(blocker, "not a directory");

        using var host = BuildHost(storageFilePath: Path.Combine(blocker, "todos.json"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync());
    }

    [Fact]
    public async Task Host_CorruptedStorageFile_FailsToStart()
    {
        const string corrupted = "{ this is not json";
        WriteStorageFile(corrupted);

        using var host = BuildHost(seedSampleData: true);

        await Assert.ThrowsAsync<JsonException>(() => host.StartAsync());
        Assert.Equal(corrupted, File.ReadAllText(StorageFilePath));
    }

    [Fact]
    public void AddInMemoryTodoData_ResolvesSameRepositoryForInterfaceAndHostedService()
    {
        using var host = BuildHost();

        Assert.Same(
            host.Services.GetRequiredService<InMemoryTodoRepository>(),
            host.Services.GetRequiredService<ITodoRepository>());
        Assert.Contains(host.Services.GetServices<IHostedService>(), service => service is TodoStorageHostedService);
    }
}
