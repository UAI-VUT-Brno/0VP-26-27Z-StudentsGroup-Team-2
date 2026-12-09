using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace UAI.ZeroVP.Data.InMemory;

/// <summary>
/// Ties <see cref="InMemoryTodoRepository"/> to the application lifetime.
/// <para>
/// Startup: <see cref="StartAsync"/> runs before the web server accepts requests and calls
/// <see cref="InMemoryTodoRepository.InitializeAsync"/>, which checks that the storage directory
/// is writable and loads (or seeds) the tasks. A failure stops the application right away.
/// </para>
/// <para>
/// Shutdown: every change is already written through, so <see cref="StopAsync"/> only writes
/// tasks that could not be saved while running (see <see cref="InMemoryTodoRepository.SaveToFileAsync"/>).
/// </para>
/// </summary>
public sealed class TodoStorageHostedService : IHostedService
{
    private readonly InMemoryTodoRepository _repository;
    private readonly ILogger<TodoStorageHostedService> _logger;

    /// <summary>Creates the service for the given repository.</summary>
    /// <param name="repository">Repository to initialize on startup and save on shutdown.</param>
    /// <param name="logger">Logger for errors while saving on shutdown.</param>
    /// <exception cref="ArgumentNullException">Any of the arguments is <c>null</c>.</exception>
    public TodoStorageHostedService(InMemoryTodoRepository repository, ILogger<TodoStorageHostedService> logger)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(logger);

        _repository = repository;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken) => _repository.InitializeAsync(cancellationToken);

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _repository.SaveToFileAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or OperationCanceledException or JsonException)
        {
            // The rest of the shutdown must go on; the error is only logged.
            _logger.LogError(ex, "Saving the tasks on shutdown failed.");
        }
    }
}
