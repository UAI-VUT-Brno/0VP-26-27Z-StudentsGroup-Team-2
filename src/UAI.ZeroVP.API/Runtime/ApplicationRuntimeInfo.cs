namespace UAI.ZeroVP.API.Runtime;

/// <summary>
/// Holds process-lifetime metadata initialized once at startup for diagnostics and OpenAPI.
/// </summary>
public sealed class ApplicationRuntimeInfo
{
    /// <summary>Default API contract version used when <c>Api:Version</c> is not configured.</summary>
    public const string DefaultApiVersion = "v1";

    /// <summary>Configuration key holding the logical API contract version.</summary>
    public const string ApiVersionConfigurationKey = "Api:Version";

    /// <summary>Initializes runtime metadata for the running API instance.</summary>
    /// <param name="startedAtUtc">UTC timestamp recorded when the host started.</param>
    /// <param name="apiVersion">Logical API contract version.</param>
    /// <exception cref="ArgumentException"><paramref name="apiVersion"/> is null, empty, or whitespace.</exception>
    public ApplicationRuntimeInfo(DateTimeOffset startedAtUtc, string apiVersion = DefaultApiVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiVersion);

        StartedAtUtc = startedAtUtc;
        ApiVersion = apiVersion.Trim();
    }

    /// <summary>UTC timestamp when the application started.</summary>
    public DateTimeOffset StartedAtUtc { get; }

    /// <summary>Logical API contract version shared between OpenAPI and <c>/api/info</c>.</summary>
    public string ApiVersion { get; }

    /// <summary>Resolves the configured API contract version or falls back to <see cref="DefaultApiVersion"/>.</summary>
    /// <param name="configuration">Application configuration.</param>
    /// <returns>The trimmed API contract version.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="configuration"/> is <c>null</c>.</exception>
    public static string ResolveApiVersion(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var configured = configuration[ApiVersionConfigurationKey];
        return string.IsNullOrWhiteSpace(configured) ? DefaultApiVersion : configured.Trim();
    }

    /// <summary>Computes elapsed uptime from <see cref="StartedAtUtc"/> to <paramref name="nowUtc"/>.</summary>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns>Non-negative elapsed uptime.</returns>
    public TimeSpan GetUptime(DateTimeOffset nowUtc)
    {
        var uptime = nowUtc - StartedAtUtc;
        return uptime < TimeSpan.Zero ? TimeSpan.Zero : uptime;
    }
}
