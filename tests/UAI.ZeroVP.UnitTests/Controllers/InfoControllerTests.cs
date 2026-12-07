using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using UAI.ZeroVP.API.Controllers;
using UAI.ZeroVP.API.Runtime;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.DTO.Responses;
using Xunit;

namespace UAI.ZeroVP.UnitTests.Controllers;

public class InfoControllerTests
{
    private static readonly DateTimeOffset StartedAt = new(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 11, 30, 15, TimeSpan.Zero);

    private readonly Mock<ITodoRepository> _repositoryMock = new(MockBehavior.Strict);
    private readonly Mock<IHostEnvironment> _environmentMock = new();

    private static InfoController CreateController(
        ITodoRepository repository,
        IHostEnvironment environment,
        DateTimeOffset? nowUtc = null,
        ApplicationRuntimeInfo? runtimeInfo = null,
        IConfiguration? configuration = null)
    {
        return new InfoController(
            repository,
            environment,
            new FixedTimeProvider(nowUtc ?? Now),
            runtimeInfo ?? new ApplicationRuntimeInfo(StartedAt),
            configuration ?? new ConfigurationBuilder().Build());
    }

    [Fact]
    public async Task Get_ReturnsOkResult_WithExpectedInstanceInfo()
    {
        // Arrange
        var expectedEnvironment = "TestingEnvironment";
        var expectedTodoCount = 42;
        var expectedMachineName = Environment.MachineName;

        _environmentMock.Setup(e => e.EnvironmentName).Returns(expectedEnvironment);
        _repositoryMock
            .Setup(r => r.CountAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedTodoCount);

        var sut = CreateController(_repositoryMock.Object, _environmentMock.Object);

        // Act
        var actionResult = await sut.Get(CancellationToken.None);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        var dto = okResult.Value.Should().BeOfType<InstanceInfoDto>().Subject;

        dto.InstanceId.Should().Be(expectedMachineName);
        dto.MachineName.Should().Be(expectedMachineName);
        dto.Environment.Should().Be(expectedEnvironment);
        dto.Version.Should().Be(ApplicationRuntimeInfo.DefaultApiVersion);
        dto.UtcNow.Should().Be(Now);
        dto.Uptime.Should().Be(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(30) + TimeSpan.FromSeconds(15));
        dto.TodoCount.Should().Be(expectedTodoCount);
        _repositoryMock.VerifyAll();
    }

    [Fact]
    public async Task Get_WhenInstanceIdConfigured_ReturnsTrimmedConfiguredInstanceId()
    {
        // Arrange
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["InstanceId"] = "  instance-2  "
            })
            .Build();

        _environmentMock.Setup(e => e.EnvironmentName).Returns("Development");
        _repositoryMock
            .Setup(r => r.CountAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(4);

        var sut = CreateController(_repositoryMock.Object, _environmentMock.Object, configuration: configuration);

        // Act
        var actionResult = await sut.Get(CancellationToken.None);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        var dto = okResult.Value.Should().BeOfType<InstanceInfoDto>().Subject;
        dto.InstanceId.Should().Be("instance-2");
        _repositoryMock.VerifyAll();
    }

    [Fact]
    public async Task Get_WhenCustomApiVersionConfigured_ReturnsConfiguredVersion()
    {
        _environmentMock.Setup(e => e.EnvironmentName).Returns("Production");
        _repositoryMock
            .Setup(r => r.CountAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var runtimeInfo = new ApplicationRuntimeInfo(StartedAt, "v2");
        var sut = CreateController(_repositoryMock.Object, _environmentMock.Object, runtimeInfo: runtimeInfo);

        var actionResult = await sut.Get(CancellationToken.None);

        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        var dto = okResult.Value.Should().BeOfType<InstanceInfoDto>().Subject;
        dto.Version.Should().Be("v2");
        _repositoryMock.VerifyAll();
    }

    [Fact]
    public async Task Get_PassesCancellationToken_ToRepository()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var token = cts.Token;

        _environmentMock.Setup(e => e.EnvironmentName).Returns("Testing");
        _repositoryMock
            .Setup(r => r.CountAsync(token))
            .ReturnsAsync(0);

        var sut = CreateController(_repositoryMock.Object, _environmentMock.Object);

        // Act
        await sut.Get(token);

        // Assert
        _repositoryMock.Verify(r => r.CountAsync(token), Times.Once);
    }

    [Fact]
    public async Task Get_WhenRepositoryThrows_PropagatesException()
    {
        // Arrange
        var expectedException = new TimeoutException("Database is dead");
        _repositoryMock
            .Setup(r => r.CountAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(expectedException);

        var sut = CreateController(_repositoryMock.Object, _environmentMock.Object);

        // Act
        Func<Task> act = async () => await sut.Get(CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<TimeoutException>()
            .WithMessage("Database is dead");
    }

    [Fact]
    public void InstanceInfoDto_DoesNotExposeProcessIdProperty()
    {
        typeof(InstanceInfoDto).GetProperty("ProcessId").Should().BeNull();
    }

    [Fact]
    public void Controller_DeclaresInternalServerErrorProducesResponseTypeAttribute()
    {
        var attributes = typeof(InfoController).GetCustomAttributes<ProducesResponseTypeAttribute>(inherit: false);

        attributes.Should().Contain(attr =>
            attr.StatusCode == StatusCodes.Status500InternalServerError
            && attr.Type == typeof(ProblemDetails));
    }

    [Fact]
    public void Constructor_NullArgument_ThrowsArgumentNullException()
    {
        var timeProvider = new FixedTimeProvider(Now);
        var runtimeInfo = new ApplicationRuntimeInfo(StartedAt);
        var configuration = new ConfigurationBuilder().Build();

        AssertConstructorNullGuard("repository", [null, _environmentMock.Object, timeProvider, runtimeInfo, configuration]);
        AssertConstructorNullGuard("environment", [_repositoryMock.Object, null, timeProvider, runtimeInfo, configuration]);
        AssertConstructorNullGuard("timeProvider", [_repositoryMock.Object, _environmentMock.Object, null, runtimeInfo, configuration]);
        AssertConstructorNullGuard("runtimeInfo", [_repositoryMock.Object, _environmentMock.Object, timeProvider, null, configuration]);
        AssertConstructorNullGuard("configuration", [_repositoryMock.Object, _environmentMock.Object, timeProvider, runtimeInfo, null]);
    }

    [Theory]
    [InlineData(null, "v1")]
    [InlineData("", "v1")]
    [InlineData("   ", "v1")]
    [InlineData("v2", "v2")]
    [InlineData("  v2.1  ", "v2.1")]
    public void ApplicationRuntimeInfo_ResolveApiVersion_ReturnsDefaultOrTrimmedValue(string? configured, string expected)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [ApplicationRuntimeInfo.ApiVersionConfigurationKey] = configured
            })
            .Build();

        ApplicationRuntimeInfo.ResolveApiVersion(configuration).Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ApplicationRuntimeInfo_InvalidVersion_ThrowsArgumentException(string apiVersion)
    {
        Action act = () => _ = new ApplicationRuntimeInfo(StartedAt, apiVersion);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void ApplicationRuntimeInfo_GetUptime_ClampsNegativeSkewToZero()
    {
        var runtimeInfo = new ApplicationRuntimeInfo(StartedAt);

        runtimeInfo.GetUptime(StartedAt.AddMinutes(-5)).Should().Be(TimeSpan.Zero);
    }

    [Theory]
    [InlineData(null, "v1")]
    [InlineData("v2.0", "v2.0")]
    public async Task ApiVersion_SharesSingleSourceOfTruth_BetweenOpenApiAndInfo(string? configuredVersion, string expectedVersion)
    {
        await using var factory = CreateApiFactory(configuredVersion);
        using var client = factory.CreateClient();

        using var infoResponse = await client.GetAsync("/api/info");
        infoResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        using var infoJson = JsonDocument.Parse(await infoResponse.Content.ReadAsStringAsync());
        infoJson.RootElement.GetProperty("version").GetString().Should().Be(expectedVersion);
        infoJson.RootElement.TryGetProperty("processId", out _).Should().BeFalse();

        using var openApiResponse = await client.GetAsync("/openapi/v1.json");
        openApiResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        using var openApiJson = JsonDocument.Parse(await openApiResponse.Content.ReadAsStringAsync());
        openApiJson.RootElement.GetProperty("info").GetProperty("version").GetString().Should().Be(expectedVersion);
    }

    [Fact]
    public async Task TodosEndpoint_PostWithoutUserId_ReturnsBadRequestValidationProblemDetails()
    {
        await using var factory = CreateApiFactory(apiVersion: null);
        using var client = factory.CreateClient();
        using var content = new StringContent("""{"title":"Úkol bez vlastníka"}""", Encoding.UTF8, "application/json");

        using var response = await client.PostAsync("/api/todos", content);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem.Should().NotBeNull();
        problem.Errors.Should().ContainKey("UserId");
    }

    private static WebApplicationFactory<Program> CreateApiFactory(string? apiVersion)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Todo:StorageFilePath", "");
            builder.UseSetting("Todo:SeedSampleData", "false");
            if (apiVersion is not null)
            {
                builder.UseSetting(ApplicationRuntimeInfo.ApiVersionConfigurationKey, apiVersion);
            }

            builder.ConfigureServices(services =>
            {
                services.PostConfigure<InMemoryTodoOptions>(options =>
                {
                    options.SeedSampleData = false;
                    options.StorageFilePath = null;
                });
            });
        });
    }

    private static void AssertConstructorNullGuard(string expectedParamName, object?[] args)
    {
        var ex = Assert.Throws<TargetInvocationException>(() => Activator.CreateInstance(typeof(InfoController), args));
        var argNull = Assert.IsType<ArgumentNullException>(ex.InnerException);
        argNull.ParamName.Should().Be(expectedParamName);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
