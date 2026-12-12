using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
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
/// replica has its own independent set of tasks. Every operation still takes the in-process lock
/// (<see cref="SemaphoreSlim"/>), so the tasks are only read and changed by one request at a time.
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
        Converters = { new JsonStringEnumConverter() }
    };

    // How long an operation waits for another instance holding the lock file before it gives up.
    private static readonly TimeSpan LockFileTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LockFileRetryInterval = TimeSpan.FromMilliseconds(25);

    /// <summary>
    /// Tasks keyed by <see cref="TodoItem.Id"/>. The key gives O(1) lookup for GET, PUT and DELETE
    /// by ID and makes duplicate IDs easy to detect. A plain <see cref="Dictionary{TKey, TValue}"/>
    /// is enough: it is only read or changed while <see cref="_storageLock"/> is held.
    /// </summary>
    private readonly Dictionary<Guid, TodoItem> _items = new();
    private readonly SemaphoreSlim _storageLock = new(1, 1);
    private readonly InMemoryTodoOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<InMemoryTodoRepository> _logger;
    private readonly string? _storageFilePath;

    // True when the tasks in memory are not in the storage file (it disappeared while running).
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
    /// that the directory is writable, then loads the tasks from the file; when the file does not exist yet,
    /// it starts from scratch (with the sample data when enabled) and writes the initial file.
    /// When an existing storage file is corrupted or invalid, <see cref="JsonException"/> is thrown (fail-fast)
    /// and the file is never overwritten. Calling it again does nothing.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="UnauthorizedAccessException">The storage directory is not writable (missing permissions).</exception>
    /// <exception cref="IOException">The storage directory cannot be created or a file cannot be created in it.</exception>
    /// <exception cref="InvalidOperationException">The storage file path has no directory.</exception>
    /// <exception cref="TimeoutException">Another instance holds the storage lock file for too long.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="JsonException">The existing storage file is corrupted or contains invalid task data.</exception>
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
                await using (await AcquireLockAsync(cancellationToken))
                {
                    Seed(_items);
                }
            }

            _isInitialized = true;
            return;
        }

        EnsureStorageDirectoryIsWritable(_storageFilePath);

        await using (await AcquireStorageLockAsync(_storageFilePath, cancellationToken))
        {
            var loaded = await ReadFileIfExistsAsync(_storageFilePath, isStartup: true, cancellationToken);
            if (loaded is not null)
            {
                ReplaceItems(loaded);
                _logger.LogInformation("Loaded {Count} tasks from {StorageFilePath}.", loaded.Count, _storageFilePath);
            }
            else
            {
                var initial = new Dictionary<Guid, TodoItem>();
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
    /// the file is still missing (it was deleted while the application was running).
    /// The file is read again under the lock first: when it is valid, it already holds the latest state
    /// (possibly with newer changes of another instance sharing the file), so nothing is written.
    /// Every change is already written through, so in normal operation there is nothing to save.
    /// Does nothing when no storage file is configured.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="JsonException">The existing storage file is corrupted or contains invalid task data.</exception>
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

            await WriteFileAsync(_storageFilePath, _items.Values, cancellationToken);
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<TodoItem>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await using (await AcquireLockAsync(cancellationToken))
        {
            await ReloadFromFileAsync(cancellationToken);
            return ToSortedList(_items.Values);
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<TodoItem>> GetByStatusAsync(TodoStatus status, CancellationToken cancellationToken = default)
    {
        EnsureDefined(status);
        cancellationToken.ThrowIfCancellationRequested();

        await using (await AcquireLockAsync(cancellationToken))
        {
            await ReloadFromFileAsync(cancellationToken);
            return ToSortedList(_items.Values.Where(item => MatchesStatus(item, status)));
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<TodoItem>> GetByUserIdAsync(string userId, TodoStatus? status = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        if (status is not null)
        {
            EnsureDefined(status.Value);
        }

        cancellationToken.ThrowIfCancellationRequested();

        await using (await AcquireLockAsync(cancellationToken))
        {
            await ReloadFromFileAsync(cancellationToken);
            return FilterByUserAndStatus(_items.Values, userId, status);
        }
    }

    /// <inheritdoc />
    public async ValueTask<TodoItem?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await using (await AcquireLockAsync(cancellationToken))
        {
            await ReloadFromFileAsync(cancellationToken);
            return _items.GetValueOrDefault(id);
        }
    }

    /// <inheritdoc />
    public async ValueTask<TodoItem> AddAsync(TodoItem item, CancellationToken cancellationToken = default)
    {
        EnsureValidItem(item, nameof(item));
        cancellationToken.ThrowIfCancellationRequested();

        await using (await AcquireLockAsync(cancellationToken))
        {
            await ReloadFromFileAsync(cancellationToken);

            if (_items.ContainsKey(item.Id))
            {
                throw new InvalidOperationException($"Task with ID {item.Id} already exists.");
            }

            // Disk first, then memory: when the write fails, _items stays unchanged.
            await PersistAsync(_items.Values.Append(item), cancellationToken);
            _items.Add(item.Id, item);
            return item;
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<TodoItem>> AddRangeAsync(IReadOnlyCollection<TodoItem> items, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        cancellationToken.ThrowIfCancellationRequested();

        var toStore = ValidateBatch(items);

        await using (await AcquireLockAsync(cancellationToken))
        {
            await ReloadFromFileAsync(cancellationToken);

            if (toStore.Count == 0)
            {
                return Array.Empty<TodoItem>();
            }

            // All IDs are checked before anything is written, so the batch is stored whole or not at all.
            foreach (var item in toStore)
            {
                if (_items.ContainsKey(item.Id))
                {
                    throw new InvalidOperationException($"Task with ID {item.Id} already exists.");
                }
            }

            await PersistAsync(_items.Values.Concat(toStore), cancellationToken);
            foreach (var item in toStore)
            {
                _items.Add(item.Id, item);
            }

            return toStore;
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> UpdateAsync(TodoItem item, CancellationToken cancellationToken = default)
    {
        EnsureValidItem(item, nameof(item));
        cancellationToken.ThrowIfCancellationRequested();

        await using (await AcquireLockAsync(cancellationToken))
        {
            await ReloadFromFileAsync(cancellationToken);

            if (!_items.ContainsKey(item.Id))
            {
                return false;
            }

            await PersistAsync(_items.Values.Select(existing => existing.Id == item.Id ? item : existing), cancellationToken);
            _items[item.Id] = item;
            return true;
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await using (await AcquireLockAsync(cancellationToken))
        {
            await ReloadFromFileAsync(cancellationToken);

            if (!_items.ContainsKey(id))
            {
                return false;
            }

            await PersistAsync(_items.Values.Where(existing => existing.Id != id), cancellationToken);
            _items.Remove(id);
            return true;
        }
    }

    /// <inheritdoc />
    public async ValueTask<int> CountAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await using (await AcquireLockAsync(cancellationToken))
        {
            await ReloadFromFileAsync(cancellationToken);
            return _items.Count;
        }
    }

    /// <summary>Releases the in-process storage lock.</summary>
    public void Dispose() => _storageLock.Dispose();

    // --- Validation & mutation helpers --------------------------------------------

    private static void EnsureValidItem(TodoItem item, string paramName)
    {
        ArgumentNullException.ThrowIfNull(item, paramName);

        if (item.Id == Guid.Empty)
        {
            throw new ArgumentException("Task ID cannot be empty.", paramName);
        }
    }

    private static List<TodoItem> ValidateBatch(IReadOnlyCollection<TodoItem> items)
    {
        var seenIds = new HashSet<Guid>(items.Count);
        var toStore = new List<TodoItem>(items.Count);

        foreach (var item in items)
        {
            if (item is null)
            {
                throw new ArgumentNullException(nameof(items), "The collection contains a null task.");
            }

            if (item.Id == Guid.Empty)
            {
                throw new ArgumentException("The collection contains a task with an empty ID.", nameof(items));
            }

            if (!seenIds.Add(item.Id))
            {
                throw new InvalidOperationException($"Task with ID {item.Id} is in the batch more than once.");
            }

            toStore.Add(item);
        }

        return toStore;
    }

    /// <summary>
    /// Takes the in-process lock and, when a storage file is configured, also the cross-process lock file.
    /// Dispose the result to release them.
    /// </summary>
    private async Task<StorageLock> AcquireLockAsync(CancellationToken cancellationToken)
    {
        if (_storageFilePath is not null)
        {
            return await AcquireStorageLockAsync(_storageFilePath, cancellationToken);
        }

        await _storageLock.WaitAsync(cancellationToken);
        return new StorageLock(_storageLock, lockFile: null);
    }

    /// <summary>Reloads the tasks from the storage file; does nothing without a storage file.</summary>
    private async Task ReloadFromFileAsync(CancellationToken cancellationToken)
    {
        if (_storageFilePath is not null)
        {
            await ReloadAsync(_storageFilePath, cancellationToken);
        }
    }

    /// <summary>Writes the given tasks to the storage file; does nothing without a storage file.</summary>
    private async Task PersistAsync(IEnumerable<TodoItem> items, CancellationToken cancellationToken)
    {
        if (_storageFilePath is not null)
        {
            await WriteFileAsync(_storageFilePath, items, cancellationToken);
        }
    }

    // --- Storage file -------------------------------------------------------------

    /// <summary>
    /// Replaces the tasks in memory with the content of the file. When the file is missing,
    /// the tasks in memory are kept and marked as unsaved, so the shutdown writes them back.
    /// When the file is corrupted or invalid, <see cref="JsonException"/> propagates (fail-fast).
    /// </summary>
    private async Task ReloadAsync(string storageFilePath, CancellationToken cancellationToken)
    {
        var loaded = await ReadFileIfExistsAsync(storageFilePath, isStartup: false, cancellationToken);
        if (loaded is null)
        {
            _hasUnsavedChanges = true;
            return;
        }

        ReplaceItems(loaded);
        _hasUnsavedChanges = false;
    }

    private void ReplaceItems(IEnumerable<TodoItem> items)
    {
        _items.Clear();
        foreach (var item in items)
        {
            _items[item.Id] = item;
        }
    }

    /// <summary>
    /// Checks once at startup that the storage directory exists (creating it if needed) and that
    /// a file can be created in it, so a wrong volume permission stops the application immediately
    /// instead of failing the first request that changes a task. The original
    /// <see cref="UnauthorizedAccessException"/> or <see cref="IOException"/> is not caught or wrapped:
    /// it stops the startup as it is, so the administrator sees the real cause.
    /// </summary>
    private static void EnsureStorageDirectoryIsWritable(string storageFilePath)
    {
        var directory = Path.GetDirectoryName(storageFilePath)
            ?? throw new InvalidOperationException($"Storage file path '{storageFilePath}' has no directory.");

        var probePath = Path.Combine(directory, $".write-check-{Guid.NewGuid():N}.tmp");
        Directory.CreateDirectory(directory);

        using var probe = new FileStream(probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
    }

    /// <summary>
    /// Reads the tasks from the file. Returns <c>null</c> only when the file does not exist yet.
    /// Throws <see cref="JsonException"/> when an existing file is malformed or contains invalid task data.
    /// </summary>
    private async Task<List<TodoItem>?> ReadFileIfExistsAsync(string path, bool isStartup, CancellationToken cancellationToken)
    {
        List<TodoItem>? items;
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
            items = await JsonSerializer.DeserializeAsync<List<TodoItem>>(stream, JsonOptions, cancellationToken);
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

            return null;
        }

        if (items is null)
        {
            throw new JsonException($"Storage file '{path}' does not contain a task list.");
        }

        var seenIds = new HashSet<Guid>(items.Count);
        foreach (var item in items)
        {
            if (item is null)
            {
                throw new JsonException($"Storage file '{path}' contains a null task entry.");
            }

            if (item.Id == Guid.Empty)
            {
                throw new JsonException($"Storage file '{path}' contains a task with an empty GUID.");
            }

            if (string.IsNullOrWhiteSpace(item.Title))
            {
                throw new JsonException($"Task '{item.Id}' in '{path}' has no title.");
            }

            if (string.IsNullOrWhiteSpace(item.UserId))
            {
                throw new JsonException($"Task '{item.Id}' in '{path}' has no userId.");
            }

            if (!seenIds.Add(item.Id))
            {
                throw new JsonException($"Storage file '{path}' contains duplicate task ID '{item.Id}'.");
            }
        }

        return items;
    }

    /// <summary>
    /// Writes the tasks to a temporary file and then replaces the storage file with it, so an interrupted
    /// write never leaves a half-written (corrupted) file behind. The caller holds the lock file,
    /// so no other instance writes the temporary file or replaces the storage file at the same time.
    /// </summary>
    private async Task WriteFileAsync(string path, IEnumerable<TodoItem> items, CancellationToken cancellationToken)
    {
        // Order inside the file only (oldest first, stable diffs of todos.json); the order returned
        // by the API is defined separately in ToSortedList.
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
    /// Opens <c>&lt;StorageFilePath&gt;.lock</c> exclusively (<see cref="FileShare.None"/>) and keeps it open
    /// for the whole operation.
    /// <para>
    /// Why: several instances (e.g. <c>api-1</c> and <c>api-2</c>) share one <c>todos.json</c>. Each operation
    /// reads the file, changes the tasks and writes the file back; if two instances did that at the same
    /// time, the later write would overwrite the earlier one. The <see cref="SemaphoreSlim"/> only protects
    /// against other requests in the same process, so a lock that every process sees is needed: only one
    /// process at a time can open the lock file with <see cref="FileShare.None"/>. On Windows the operating
    /// system enforces this; on Linux .NET emulates it with an advisory lock, which holds between .NET
    /// processes using the same file system (e.g. the shared Docker volume).
    /// </para>
    /// <para>
    /// How: while another instance holds the file, opening fails with an <see cref="IOException"/> (sharing
    /// violation), so it is retried every <see cref="LockFileRetryInterval"/> (25 ms). After
    /// <see cref="LockFileTimeout"/> (10 s) a <see cref="TimeoutException"/> is thrown instead of waiting
    /// forever. Missing permissions (<see cref="UnauthorizedAccessException"/>) and a missing directory
    /// (<see cref="FileNotFoundException"/>, <see cref="DirectoryNotFoundException"/>) are not retried,
    /// because waiting does not fix them. The lock file itself stays empty; only holding it open matters.
    /// </para>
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

    /// <summary>
    /// Holds the storage locks; disposing releases the lock file first (when one is used) and then the semaphore.
    /// Without a storage file there is no lock file and only the semaphore is held.
    /// </summary>
    private sealed class StorageLock(SemaphoreSlim semaphore, FileStream? lockFile) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                if (lockFile is not null)
                {
                    await lockFile.DisposeAsync();
                }
            }
            finally
            {
                semaphore.Release();
            }
        }
    }

    // --- Querying helpers -----------------------------------------------------------

    private static IReadOnlyList<TodoItem> FilterByUserAndStatus(IEnumerable<TodoItem> items, string userId, TodoStatus? status) =>
        ToSortedList(items.Where(item =>
            StringComparer.Ordinal.Equals(item.UserId, userId)
            && (status is null || MatchesStatus(item, status.Value))));

    /// <summary>
    /// The only definition of the order in which tasks are returned (REST and MCP): <see cref="TodoItem.Priority"/>
    /// descending, then <see cref="TodoItem.CreatedAtUtc"/> ascending (oldest first), then <see cref="TodoItem.Id"/>,
    /// so tasks with the same priority and creation time always come back in the same order.
    /// The list is sorted on every read. That is fine for the expected number of tasks;
    /// a large data set would need paging or a database index instead.
    /// </summary>
    private static IReadOnlyList<TodoItem> ToSortedList(IEnumerable<TodoItem> items) => items
        .OrderByDescending(item => item.Priority)
        .ThenBy(item => item.CreatedAtUtc)
        .ThenBy(item => item.Id)
        .ToList();

    private static bool MatchesStatus(TodoItem item, TodoStatus status) => status switch
    {
        TodoStatus.Open => !item.IsCompleted,
        TodoStatus.Closed => item.IsCompleted,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown task status.")
    };

    private static void EnsureDefined(TodoStatus status)
    {
        if (!Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown task status.");
        }
    }

    // --- Sample data ----------------------------------------------------------------

    /// <summary>
    /// Inserts sample tasks, so the API does not return an empty list right after startup.
    /// The dataset is large enough to try out filtering (e.g. via the MCP tool <c>list_todos</c>):
    /// several users including the shared owner <c>team</c>, open and closed tasks for each of them,
    /// all priorities, and tasks with and without a due date (including an overdue one).
    /// </summary>
    private void Seed(Dictionary<Guid, TodoItem> target)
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
