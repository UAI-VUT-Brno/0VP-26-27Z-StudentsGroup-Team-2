using Microsoft.AspNetCore.Mvc;
using UAI.ZeroVP.API.Runtime;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.DTO.Responses;

namespace UAI.ZeroVP.API.Controllers;

/// <summary>
/// Diagnostický endpoint. Ve výuce Dockeru ukazuje, která instance
/// (kontejner) požadavek obsloužila a kolik dat má právě ve své paměti.
/// </summary>
[ApiController]
[Route("api/info")]
[Produces("application/json")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
public sealed class InfoController : ControllerBase
{
    private readonly ITodoRepository _repository;
    private readonly IHostEnvironment _environment;
    private readonly TimeProvider _timeProvider;
    private readonly ApplicationRuntimeInfo _runtimeInfo;
    private readonly IConfiguration _configuration;

    /// <summary>Vytvoří kontroler se závislostmi z DI kontejneru.</summary>
    /// <param name="repository">Úložiště úkolů.</param>
    /// <param name="environment">Informace o hostitelském prostředí.</param>
    /// <param name="timeProvider">Zdroj času v UTC.</param>
    /// <param name="runtimeInfo">Metadata spuštěné instance API.</param>
    /// <param name="configuration">Konfigurace aplikace.</param>
    /// <exception cref="ArgumentNullException">Některá z povinných závislostí je <c>null</c>.</exception>
    public InfoController(
        ITodoRepository repository,
        IHostEnvironment environment,
        TimeProvider timeProvider,
        ApplicationRuntimeInfo runtimeInfo,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(runtimeInfo);
        ArgumentNullException.ThrowIfNull(configuration);

        _repository = repository;
        _environment = environment;
        _timeProvider = timeProvider;
        _runtimeInfo = runtimeInfo;
        _configuration = configuration;
    }

    /// <summary>Vrátí informace o běžící instanci API.</summary>
    /// <param name="cancellationToken">Token pro zrušení operace.</param>
    /// <response code="200">Popis instance včetně počtu úkolů v paměti.</response>
    /// <response code="500">Neočekávaná chyba serveru (<see cref="ProblemDetails"/>).</response>
    [HttpGet]
    [ProducesResponseType(typeof(InstanceInfoDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<InstanceInfoDto>> Get(CancellationToken cancellationToken)
    {
        var configuredInstanceId = _configuration["InstanceId"]
            ?? Environment.GetEnvironmentVariable("InstanceId")
            ?? Environment.GetEnvironmentVariable("INSTANCE_ID");

        var machineName = Environment.MachineName;
        var instanceId = !string.IsNullOrWhiteSpace(configuredInstanceId)
            ? configuredInstanceId.Trim()
            : machineName;

        var nowUtc = _timeProvider.GetUtcNow();
        var todoCount = await _repository.CountAsync(cancellationToken);

        return Ok(new InstanceInfoDto
        {
            InstanceId = instanceId,
            MachineName = machineName,
            Environment = _environment.EnvironmentName,
            Version = _runtimeInfo.ApiVersion,
            UtcNow = nowUtc,
            Uptime = _runtimeInfo.GetUptime(nowUtc),
            TodoCount = todoCount
        });
    }
}
