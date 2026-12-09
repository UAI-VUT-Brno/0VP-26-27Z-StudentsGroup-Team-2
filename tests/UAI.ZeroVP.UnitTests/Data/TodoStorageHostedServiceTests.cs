using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using UAI.ZeroVP.Data.InMemory;

namespace UAI.ZeroVP.UnitTests.Data;

/// <summary>
/// Tests for <see cref="TodoStorageHostedService"/>: the plain 2-method <see cref="IHostedService"/>
/// that initializes the repository on startup and saves unsaved tasks on shutdown.
/// </summary>
public sealed class TodoStorageHostedServiceTests : IDisposable
{
    private readonly InMemoryTodoRepository _repository = new(
        new InMemoryTodoOptions { SeedSampleData = true },
        TimeProvider.System,
        NullLogger<InMemoryTodoRepository>.Instance);

    public void Dispose() => _repository.Dispose();

    [Fact]
    public void Constructor_NullArgument_ThrowsArgumentNullException()
    {
        Assert.Equal(
            "repository",
            Assert.Throws<ArgumentNullException>(() => new TodoStorageHostedService(null!, NullLogger<TodoStorageHostedService>.Instance)).ParamName);
        Assert.Equal(
            "logger",
            Assert.Throws<ArgumentNullException>(() => new TodoStorageHostedService(_repository, null!)).ParamName);
    }

    [Fact]
    public void ImplementsOnlyPlainHostedService()
    {
        Assert.IsAssignableFrom<IHostedService>(new TodoStorageHostedService(_repository, NullLogger<TodoStorageHostedService>.Instance));
        Assert.False(typeof(IHostedLifecycleService).IsAssignableFrom(typeof(TodoStorageHostedService)));
    }

    [Fact]
    public async Task StartAsync_InitializesRepository()
    {
        var service = new TodoStorageHostedService(_repository, NullLogger<TodoStorageHostedService>.Instance);

        await service.StartAsync(CancellationToken.None);

        Assert.Equal(18, await _repository.CountAsync());
    }

    [Fact]
    public async Task StopAsync_WhenSavingFails_LogsErrorAndDoesNotThrow()
    {
        var logger = new Mock<ILogger<TodoStorageHostedService>>();
        var service = new TodoStorageHostedService(_repository, logger.Object);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await service.StopAsync(cts.Token);

        logger.Verify(
            l => l.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<OperationCanceledException>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once());
    }

    [Fact]
    public async Task StopAsync_WithoutStorageFile_CompletesWithoutError()
    {
        var logger = new Mock<ILogger<TodoStorageHostedService>>();
        var service = new TodoStorageHostedService(_repository, logger.Object);

        await service.StopAsync(CancellationToken.None);

        logger.Verify(
            l => l.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Never());
    }

    [Fact]
    public async Task StopAsync_WhenStorageFileIsCorrupted_LogsJsonExceptionAndDoesNotOverwriteFile()
    {
        var directory = Path.Combine(Path.GetTempPath(), "UAI.ZeroVP.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            var filePath = Path.Combine(directory, "todos.json");
            using var fileRepository = new InMemoryTodoRepository(
                new InMemoryTodoOptions { SeedSampleData = true, StorageFilePath = filePath },
                TimeProvider.System,
                NullLogger<InMemoryTodoRepository>.Instance);
            var logger = new Mock<ILogger<TodoStorageHostedService>>();
            var service = new TodoStorageHostedService(fileRepository, logger.Object);

            await service.StartAsync(CancellationToken.None);
            const string corrupted = "{ corrupted json";
            File.WriteAllText(filePath, corrupted);

            await service.StopAsync(CancellationToken.None);

            Assert.Equal(corrupted, File.ReadAllText(filePath));
            logger.Verify(
                l => l.Log(
                    LogLevel.Error,
                    It.IsAny<EventId>(),
                    It.IsAny<It.IsAnyType>(),
                    It.IsAny<JsonException>(),
                    It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                Times.Once());
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
