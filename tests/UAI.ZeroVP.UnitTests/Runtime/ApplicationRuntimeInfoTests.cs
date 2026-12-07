using System.Reflection;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using UAI.ZeroVP.API.Runtime;
using Xunit;

namespace UAI.ZeroVP.UnitTests.Runtime;

/// <summary>
/// Unit tests for <see cref="ApplicationRuntimeInfo"/>: API version resolution and uptime calculation.
/// </summary>
public sealed class ApplicationRuntimeInfoTests
{
    private static readonly DateTimeOffset StartedAt = new(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(null, "v1")]
    [InlineData("", "v1")]
    [InlineData("   ", "v1")]
    [InlineData("v2", "v2")]
    [InlineData("  v2.1  ", "v2.1")]
    public void ResolveApiVersion_ReturnsDefaultOrTrimmedValue(string? configured, string expected)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [ApplicationRuntimeInfo.ApiVersionConfigurationKey] = configured
            })
            .Build();

        ApplicationRuntimeInfo.ResolveApiVersion(configuration).Should().Be(expected);
    }

    [Fact]
    public void ResolveApiVersion_NullConfiguration_ThrowsArgumentNullException()
    {
        var method = typeof(ApplicationRuntimeInfo).GetMethod(
            nameof(ApplicationRuntimeInfo.ResolveApiVersion),
            BindingFlags.Public | BindingFlags.Static);

        Assert.NotNull(method);
        var ex = Assert.Throws<TargetInvocationException>(() => method.Invoke(null, [null]));
        var argNull = Assert.IsType<ArgumentNullException>(ex.InnerException);
        argNull.ParamName.Should().Be("configuration");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_InvalidVersion_ThrowsArgumentException(string apiVersion)
    {
        Action act = () => _ = new ApplicationRuntimeInfo(StartedAt, apiVersion);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void GetUptime_ClampsNegativeSkewToZero()
    {
        var runtimeInfo = new ApplicationRuntimeInfo(StartedAt);

        runtimeInfo.GetUptime(StartedAt.AddMinutes(-5)).Should().Be(TimeSpan.Zero);
    }
}
