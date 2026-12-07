using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.DTO.Enums;

namespace UAI.ZeroVP.Data.InMemory;

/// <summary>
/// Task storage held in the memory of the process.
/// <para>
/// Without <see cref="InMemoryTodoOptions.StorageFilePath"/> the data lives only inside the running
/// process: stopping the container (or just restarting the application) loses it, and every
/// replica has its own independent set of tasks.
/// </para>
/// <para>
/// With <see cref="InMemoryTodoOptions.StorageFilePath"/> set, the JSON file is the source of truth
/// (write-through persistence). Every operation takes an in-process lock (<see cref="SemaphoreSlim"/>)
/// and a cross-process lock (<c>&lt;StorageFilePath&gt;.lock</c> opened with <see cref="FileShare.None"/>),
/// reloads the latest state from the file, and every change is written back before it is applied
/// in memory (atomically through <c>&lt;StorageFilePath&gt;.tmp</c>). Several instances sharing one file
/// (e.g. <c>api-1</c> and <c>api-2</c> in Docker Compose) therefore see each other's changes, never
/// overwrite them, and nothing is lost when a process is killed.
/// </para>
/// <para>
/// <see cref="InitializeAsync"/> must be called once at startup (<see cref="TodoStorageHostedService"/> does it).
/// </para>
/// </summary>
public sealed class InMemoryTodoRepository : ITodoRepository, IDisposable
{
    private const string DefaultOwnerUserId = "team";

    // Same conventions as the API (camelCase, enums as strings), so the file is readable by hand.
    // Relaxed escaping keeps Czech diacritics as they are; the file is never embedded in HTML.
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers = { AllowMissingLegacyUserId }
        }
    };

    private static void AllowMissingLegacyUserId(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Type != typeof(TodoItem))
        {
            return;
        }

        foreach (var property in typeInfo.Properties)
        {
            if (string.Equals(property.Name, "userId", StringComparison.OrdinalIgnoreCase))
            {
                property.IsRequired = false;
            }
        }
    }

    // How long an operation waits for another instance holding the lock file before it gives up.
    private static readonly TimeSpan LockFileTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LockFileRetryInterval = TimeSpan.FromMilliseconds(25);

    private readonly ConcurrentDictionary<Guid, TodoItem> _items = new();
    private readonly SemaphoreSlim _storageLock = new(1, 1);
    private readonly InMemoryTodoOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<InMemoryTodoRepository> _logger;
    private readonly string? _storageFilePath;

    // True when the tasks in memory are not in the storage file (it was deleted or corrupted while running).
    private bool _hasUnsavedChanges;
    private bool _isInitialized;

    /// <summary>
    /// Creates an empty repository. No file is read here; call <see cref="InitializeAsync"/>
    /// to load the storage file or insert the sample data.
    /// </summary>
    /// <param name="options">Storage settings.</param>
    /// <param name="timeProvider">Time source, replaceable in tests.</param>
    /// <param name="logger">Logger for loading and saving the JSON file.</param>
    /// <exception cref="ArgumentNullException">Any of the arguments is <c>null</c>.</exception>
    public InMemoryTodoRepository(
        InMemoryTodoOptions options,
        TimeProvider timeProvider,
        ILogger<InMemoryTodoRepository> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;

        if (!string.IsNullOrWhiteSpace(options.StorageFilePath))
        {
            _storageFilePath = Path.GetFullPath(options.StorageFilePath);
        }
    }

    /// <summary>
    /// Prepares the storage once at startup. Without a storage file it only inserts the sample data
    /// (when <see cref="InMemoryTodoOptions.SeedSampleData"/> is set). With a storage file it first checks
    /// that the directory is writable, then loads the tasks from the file; when the file is missing or
    /// corrupted, it starts from scratch (with the sample data when enabled) and writes the initial file.
    /// Calling it again does nothing.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="InvalidOperationException">The storage directory is not writable.</exception>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_isInitialized)
        {
            return;
        }

        if (_storageFilePath is null)
        {
            if (_options.SeedSampleData)
            {
                Seed(_items);
            }

            _isInitialized = true;
            return;
        }

        EnsureStorageDirectoryIsWritable(_storageFilePath);

        await using (await AcquireStorageLockAsync(_storageFilePath, cancellationToken))
        {
            var (loaded, backfilledOwners) = await TryReadFileAsync(_storageFilePath, isStartup: true, cancellationToken);
            if (loaded is not null)
            {
                if (backfilledOwners)
                {
                    await WriteFileAsync(_storageFilePath, loaded, cancellationToken);
                }

                ReplaceItems(loaded);
                _logger.LogInformation("Loaded {Count} tasks from {StorageFilePath}.", loaded.Count, _storageFilePath);
            }
            else
            {
                var initial = new ConcurrentDictionary<Guid, TodoItem>();
                if (_options.SeedSampleData)
                {
                    Seed(initial);
                }

                await WriteFileAsync(_storageFilePath, initial.Values, cancellationToken);
                ReplaceItems(initial.Values);
            }
        }

        _isInitialized = true;
    }

    /// <summary>
    /// Writes the tasks held in memory to <see cref="InMemoryTodoOptions.StorageFilePath"/>, but only when
    /// the file is still missing or corrupted (it was deleted or damaged while the application was running).
    /// The file is read again under the lock first: when it is valid, it already holds the latest state
    /// (possibly with newer changes of another instance sharing the file), so nothing is written.
    /// Every change is already written through, so in normal operation there is nothing to save.
    /// Does nothing when no storage file is configured.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task SaveToFileAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_storageFilePath is null)
        {
            return;
        }

        await using (await AcquireStorageLockAsync(_storageFilePath, cancellationToken))
        {
            await ReloadAsync(_storageFilePath, cancellationToken);

            if (!_hasUnsavedChanges)
            {
                _logger.LogInformation("All tasks are already saved in {StorageFilePath}.", _storageFilePath);
                return;
            }

            await WriteFileAsync(_storageFilePath, _items.Values.ToList(), cancellationToken);
        }
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<TodoItem>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return ReadAsync(items => ToSortedList(items.Values), cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<TodoItem>> GetByStatusAsync(TodoStatusFilter status, CancellationToken cancellationToken = default)
    {
        EnsureDefined(status);
        cancellationToken.ThrowIfCancellationRequested();

        return ReadAsync(
            items => ToSortedList(items.Values.Where(item => MatchesStatus(item, status))),
            cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<TodoItem>> GetByUserIdAsync(string userId, TodoStatusFilter status, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        EnsureDefined(status);
        cancellationToken.ThrowIfCancellationRequested();

        return ReadAsync(
            items => ToSortedList(items.Values.Where(item =>
                StringComparer.Ordinal.Equals(item.UserId, userId) && MatchesStatus(item, status))),
            cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<TodoItem?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return ReadAsync<TodoItem?>(items =>
        {
            if (!items.TryGetValue(id, out var item))
            {
                return null;
            }

            return item.Clone();
        }, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<TodoItem> AddAsync(TodoItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        cancellationToken.ThrowIfCancellationRequested();

        var stored = item.Clone();

        return MutateAsync(items =>
        {
            if (!items.TryAdd(stored.Id, stored))
            {
                throw new InvalidOperationException($"Task with ID {stored.Id} already exists.");
            }

            return (stored.Clone(), true);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<TodoItem>> AddRangeAsync(IReadOnlyCollection<TodoItem> items, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        cancellationToken.ThrowIfCancellationRequested();

        if (items.Any(item => item is null))
        {
            throw new ArgumentNullException(nameof(items), "The collection contains a null task.");
        }

        var toStore = items.Select(item => item.Clone()).ToList();

        var duplicateId = toStore.GroupBy(item => item.Id).FirstOrDefault(group => group.Count() > 1)?.Key;
        if (duplicateId is not null)
        {
            throw new InvalidOperationException($"Task with ID {duplicateId} is in the batch more than once.");
        }

        return MutateAsync(target =>
        {
            // Items are inserted one by one. If an Id already exists (e.g. another thread
            // added it in the meantime), everything this batch has added is removed again,
            // so only part of the repetitions is never stored.
            var added = new List<TodoItem>(toStore.Count);
            foreach (var stored in toStore)
            {
                if (!target.TryAdd(stored.Id, stored))
                {
                    foreach (var rollback in added)
                    {
                        target.TryRemove(rollback.Id, out _);
                    }

                    throw new InvalidOperationException($"Task with ID {stored.Id} already exists.");
                }

                added.Add(stored);
            }

            IReadOnlyList<TodoItem> result = added.Select(item => item.Clone()).ToList();
            return (result, true);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<bool> UpdateAsync(TodoItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        cancellationToken.ThrowIfCancellationRequested();

        var replacement = item.Clone();

        return MutateAsync(items =>
        {
            // TryUpdate compares the stored value with the one just read (TodoItem is a record,
            // so the comparison is by value). If another thread has changed it in the meantime,
            // the comparison fails and the item is read again.
            // Without this loop a concurrent write would return false (404 "task not found")
            // although the task exists. The last writer wins.
            while (items.TryGetValue(replacement.Id, out var existing))
            {
                if (items.TryUpdate(replacement.Id, replacement, existing))
                {
                    return (true, true);
                }
            }

            return (false, false);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return MutateAsync(items =>
        {
            var deleted = items.TryRemove(id, out _);
            return (deleted, deleted);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<int> CountAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return ReadAsync(items => items.Count, cancellationToken);
    }

    /// <summary>Releases the in-process storage lock.</summary>
    public void Dispose() => _storageLock.Dispose();

    // --- Read and write paths ---------------------------------------------------

    /// <summary>
    /// Runs a query over the tasks. Without a storage file it completes synchronously
    /// (no allocation); with a storage file it reads the latest state of the file first.
    /// </summary>
    private ValueTask<T> ReadAsync<T>(Func<ConcurrentDictionary<Guid, TodoItem>, T> query, CancellationToken cancellationToken)
    {
        if (_storageFilePath is null)
        {
            return new ValueTask<T>(query(_items));
        }

        return ReadFromStorageAsync(_storageFilePath, query, cancellationToken);
    }

    private async ValueTask<T> ReadFromStorageAsync<T>(
        string storageFilePath,
        Func<ConcurrentDictionary<Guid, TodoItem>, T> query,
        CancellationToken cancellationToken)
    {
        await using (await AcquireStorageLockAsync(storageFilePath, cancellationToken))
        {
            await ReloadAsync(storageFilePath, cancellationToken);
            return query(_items);
        }
    }

    /// <summary>
    /// Applies a change to the tasks. The mutation returns its result and whether it changed anything.
    /// Without a storage file it works directly on the dictionary and completes synchronously.
    /// With a storage file it reloads the latest state, applies the change to a copy, writes the copy
    /// to the file and only then replaces the state in memory, so a failed write changes nothing.
    /// </summary>
    private ValueTask<T> MutateAsync<T>(
        Func<ConcurrentDictionary<Guid, TodoItem>, (T Result, bool Changed)> mutation,
        CancellationToken cancellationToken)
    {
        if (_storageFilePath is null)
        {
            return new ValueTask<T>(mutation(_items).Result);
        }

        return MutateStorageAsync(_storageFilePath, mutation, cancellationToken);
    }

    private async ValueTask<T> MutateStorageAsync<T>(
        string storageFilePath,
        Func<ConcurrentDictionary<Guid, TodoItem>, (T Result, bool Changed)> mutation,
        CancellationToken cancellationToken)
    {
        await using (await AcquireStorageLockAsync(storageFilePath, cancellationToken))
        {
            await ReloadAsync(storageFilePath, cancellationToken);

            var working = new ConcurrentDictionary<Guid, TodoItem>(_items);
            var (result, changed) = mutation(working);

            if (changed)
            {
                await WriteFileAsync(storageFilePath, working.Values, cancellationToken);
                ReplaceItems(working.Values);
            }

            return result;
        }
    }

    /// <summary>
    /// Replaces the tasks in memory with the content of the file. When the file is missing or corrupted,
    /// the tasks in memory are kept and marked as unsaved, so the next change or the shutdown writes them back.
    /// After a successful load the tasks in memory match the file again, so they are marked as saved.
    /// </summary>
    private async Task ReloadAsync(string storageFilePath, CancellationToken cancellationToken)
    {
        var (loaded, backfilledOwners) = await TryReadFileAsync(storageFilePath, isStartup: false, cancellationToken);
        if (loaded is null)
        {
            _hasUnsavedChanges = true;
            return;
        }

        if (backfilledOwners)
        {
            await WriteFileAsync(storageFilePath, loaded, cancellationToken);
        }

        ReplaceItems(loaded);
        _hasUnsavedChanges = false;
    }

    private void ReplaceItems(IEnumerable<TodoItem> items)
    {
        var snapshot = items.ToList();

        _items.Clear();
        foreach (var item in snapshot)
        {
            _items[item.Id] = item;
        }
    }

    // --- Storage file -------------------------------------------------------------

    /// <summary>
    /// Checks once at startup that the storage directory exists (creating it if needed) and that
    /// a file can be created in it, so a wrong volume permission stops the application immediately
    /// instead of failing the first request that changes a task.
    /// </summary>
    private static void EnsureStorageDirectoryIsWritable(string storageFilePath)
    {
        var directory = Path.GetDirectoryName(storageFilePath)
            ?? throw new InvalidOperationException($"Storage file path '{storageFilePath}' has no directory.");

        var probePath = Path.Combine(directory, $".write-check-{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(directory);

            using var probe = new FileStream(probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            throw new InvalidOperationException($"Storage directory '{directory}' is not writable.", ex);
        }
    }

    /// <summary>
    /// Reads the tasks from the file. Returns <c>null</c> when the file does not exist or is corrupted.
    /// </summary>
    private async Task<(List<TodoItem>? Items, bool BackfilledOwners)> TryReadFileAsync(string path, bool isStartup, CancellationToken cancellationToken)
    {
        List<TodoItem?>? items;
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
            items = await JsonSerializer.DeserializeAsync<List<TodoItem?>>(stream, JsonOptions, cancellationToken);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            if (isStartup)
            {
                _logger.LogInformation("Storage file {StorageFilePath} does not exist, starting from scratch.", path);
            }
            else
            {
                _logger.LogWarning("Storage file {StorageFilePath} has disappeared, keeping the tasks in memory.", path);
            }

            return (null, false);
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Storage file {StorageFilePath} is corrupted, it will be replaced.", path);
            return (null, false);
        }

        if (items is null || items.Any(item => item is null))
        {
            _logger.LogError("Storage file {StorageFilePath} does not contain a list of tasks, it will be replaced.", path);
            return (null, false);
        }

        var loaded = items.OfType<TodoItem>().ToList();
        bool backfilledOwners = false;
        foreach (var item in loaded)
        {
            if (string.IsNullOrWhiteSpace(item.UserId))
            {
                item.UserId = DefaultOwnerUserId;
                backfilledOwners = true;
                _logger.LogWarning(
                    "Task {TodoId} in {StorageFilePath} has no userId; assigning default owner '{DefaultOwner}'.",
                    item.Id,
                    path,
                    DefaultOwnerUserId);
            }
        }

        return (loaded, backfilledOwners);
    }

    /// <summary>
    /// Writes the tasks to a temporary file and then replaces the storage file with it, so an interrupted
    /// write never leaves a half-written (corrupted) file behind. The caller holds the lock file,
    /// so no other instance writes the temporary file or replaces the storage file at the same time.
    /// </summary>
    private async Task WriteFileAsync(string path, IEnumerable<TodoItem> items, CancellationToken cancellationToken)
    {
        var ordered = items
            .OrderBy(item => item.CreatedAtUtc)
            .ThenBy(item => item.Id)
            .ToList();

        var tempFilePath = $"{path}.tmp";
        try
        {
            await using (var stream = new FileStream(tempFilePath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(stream, ordered, JsonOptions, cancellationToken);
            }

            File.Move(tempFilePath, path, overwrite: true);
        }
        finally
        {
            // After a successful move the temporary file no longer exists; otherwise
            // (failed write, cancellation) it must not be left on disk.
            TryDeleteFile(tempFilePath);
        }

        _hasUnsavedChanges = false;
        _logger.LogDebug("Saved {Count} tasks to {StorageFilePath}.", ordered.Count, path);
    }

    private void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            _logger.LogWarning(ex, "Could not delete temporary file {TempFilePath}.", path);
        }
    }

    // --- Locking ------------------------------------------------------------------

    /// <summary>
    /// Takes the in-process lock and then the cross-process lock file. Dispose the result to release both.
    /// </summary>
    private async Task<StorageLock> AcquireStorageLockAsync(string storageFilePath, CancellationToken cancellationToken)
    {
        await _storageLock.WaitAsync(cancellationToken);
        try
        {
            var lockFile = await OpenLockFileAsync($"{storageFilePath}.lock", cancellationToken);
            return new StorageLock(_storageLock, lockFile);
        }
        catch
        {
            _storageLock.Release();
            throw;
        }
    }

    /// <summary>
    /// Opens the lock file exclusively. While another instance holds it, opening fails with an
    /// <see cref="IOException"/> (sharing violation); the wait is bounded by <see cref="LockFileTimeout"/>.
    /// Missing permissions (<see cref="UnauthorizedAccessException"/>) are not retried.
    /// </summary>
    private static async Task<FileStream> OpenLockFileAsync(string lockFilePath, CancellationToken cancellationToken)
    {
        var waiting = Stopwatch.StartNew();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(lockFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException ex) when (ex is not FileNotFoundException and not DirectoryNotFoundException)
            {
                if (waiting.Elapsed >= LockFileTimeout)
                {
                    throw new TimeoutException($"The storage lock file '{lockFilePath}' is held by another instance for more than {LockFileTimeout.TotalSeconds} s.", ex);
                }
            }

            await Task.Delay(LockFileRetryInterval, cancellationToken);
        }
    }

    /// <summary>Holds both storage locks; disposing releases the lock file first and then the semaphore.</summary>
    private sealed class StorageLock(SemaphoreSlim semaphore, FileStream lockFile) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await lockFile.DisposeAsync();
            }
            finally
            {
                semaphore.Release();
            }
        }
    }

    // --- Querying helpers -----------------------------------------------------------

    // Order() uses TodoItem.CompareTo, so the sort order is defined in one place.
    private static IReadOnlyList<TodoItem> ToSortedList(IEnumerable<TodoItem> items) => items
        .Order()
        .Select(item => item.Clone())
        .ToList();

    private static bool MatchesStatus(TodoItem item, TodoStatusFilter status) => status switch
    {
        TodoStatusFilter.Open => !item.IsCompleted,
        TodoStatusFilter.Completed => item.IsCompleted,
        _ => true
    };

    private static void EnsureDefined(TodoStatusFilter status)
    {
        if (!Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown task status filter.");
        }
    }

    // --- Sample data ----------------------------------------------------------------

    /// <summary>
    /// Inserts sample tasks, so the API does not return an empty list right after startup.
    /// The dataset is large enough to try out filtering (e.g. via the MCP tool <c>list_todos</c>):
    /// several users including the shared owner <c>team</c>, open and completed tasks for each of them,
    /// all priorities, and tasks with and without a due date (including an overdue one).
    /// </summary>
    private void Seed(ConcurrentDictionary<Guid, TodoItem> target)
    {
        var now = _timeProvider.GetUtcNow();

        void Add(
            string title,
            string description,
            TodoPriority priority,
            bool isCompleted,
            DateTimeOffset createdAtUtc,
            string userId,
            DateTimeOffset? dueAtUtc = null)
        {
            var item = new TodoItem
            {
                Id = Guid.NewGuid(),
                Title = title,
                Description = description,
                Priority = priority,
                IsCompleted = isCompleted,
                CreatedAtUtc = createdAtUtc,
                CompletedAtUtc = isCompleted ? createdAtUtc.AddHours(1) : null,
                DueAtUtc = dueAtUtc,
                UserId = userId,
                UpdatedAtUtc = createdAtUtc
            };

            target[item.Id] = item;
        }

        // team (shared tasks)
        Add("Připravit ukázkové API", "Tři projekty: DTO, Data, API.", TodoPriority.High, isCompleted: true, now.AddDays(-2), DefaultOwnerUserId);
        Add("Napsat Dockerfile", "Vícefázový build nad SDK a runtime image.", TodoPriority.High, isCompleted: false, now.AddDays(-1), DefaultOwnerUserId);
        Add("Vyzkoušet docker compose", "Spustit API ve dvou replikách.", TodoPriority.Normal, isCompleted: false, now.AddHours(-3), DefaultOwnerUserId, dueAtUtc: now.AddDays(2));
        Add("Uklidit nepoužité image", "docker image prune", TodoPriority.Low, isCompleted: false, now.AddMinutes(-30), DefaultOwnerUserId);

        // alice
        Add("Navrhnout MCP nástroje", "list_todos a get_todo, pouze pro čtení.", TodoPriority.High, isCompleted: true, now.AddDays(-5), "alice", dueAtUtc: now.AddDays(-3));
        Add("Otestovat MCP v Inspectoru", "Ověřit filtry isCompleted a userId.", TodoPriority.High, isCompleted: false, now.AddDays(-1), "alice", dueAtUtc: now.AddDays(1));
        Add("Doplnit popisy parametrů", "Popisy, které uvidí jazykový model.", TodoPriority.Normal, isCompleted: false, now.AddHours(-6), "alice");
        Add("Projít logy z CI", "Zkontrolovat varování při buildu.", TodoPriority.Low, isCompleted: true, now.AddDays(-4), "alice");
        Add("Sepsat poznámky k MCP", "Krátký návod pro tým.", TodoPriority.Low, isCompleted: false, now.AddHours(-2), "alice", dueAtUtc: now.AddDays(7));

        // bob
        Add("Nastavit JSON perzistenci", "Ukládání do data/todos.json.", TodoPriority.High, isCompleted: true, now.AddDays(-6), "bob", dueAtUtc: now.AddDays(-4));
        Add("Zkontrolovat zranitelné balíčky", "dotnet list package --vulnerable", TodoPriority.High, isCompleted: false, now.AddHours(-12), "bob", dueAtUtc: now.AddHours(12));
        Add("Ověřit sdílený svazek v compose", "Obě instance musí vidět stejná data.", TodoPriority.Normal, isCompleted: false, now.AddDays(-2), "bob", dueAtUtc: now.AddDays(2));
        Add("Aktualizovat README", "Popsat nové funkce.", TodoPriority.Normal, isCompleted: true, now.AddDays(-3), "bob");
        Add("Smazat staré větve", "Po merge pull requestů.", TodoPriority.Low, isCompleted: false, now.AddMinutes(-20), "bob");

        // charlie
        Add("Spustit dvě instance API", "Porty 5258 a 5259.", TodoPriority.High, isCompleted: false, now.AddDays(-3), "charlie", dueAtUtc: now.AddDays(-1));
        Add("Připravit zátěžový test k6", "50 virtuálních uživatelů.", TodoPriority.Normal, isCompleted: true, now.AddDays(-7), "charlie", dueAtUtc: now.AddDays(-5));
        Add("Napsat integrační testy MCP", "Testy nad ukázkovými daty.", TodoPriority.Normal, isCompleted: false, now.AddHours(-1), "charlie", dueAtUtc: now.AddDays(3));
        Add("Porovnat odezvy instancí", "Hlavička X-Response-Time-Ms.", TodoPriority.Low, isCompleted: true, now.AddDays(-2), "charlie");
    }
}
