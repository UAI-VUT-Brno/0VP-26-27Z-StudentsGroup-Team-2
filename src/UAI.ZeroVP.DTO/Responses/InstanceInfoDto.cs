namespace UAI.ZeroVP.DTO.Responses;

/// <summary>
/// Informace o běžící instanci API.
/// Při souběžném běhu více instancí ukazuje, která z nich požadavek obsloužila.
/// Každá instance drží úkoly ve vlastní paměti procesu a sdílený JSON soubor
/// průběžně synchronizuje (write-through).
/// </summary>
public sealed record InstanceInfoDto
{
    /// <summary>Jednoznačný identifikátor instance (z konfigurace InstanceId, jinak jméno stroje).</summary>
    /// <example>instance-1</example>
    public required string InstanceId { get; init; }

    /// <summary>Jméno stroje – v kontejneru odpovídá jeho hostname (zkrácené ID kontejneru).</summary>
    /// <example>zerovp-app-6d8b9</example>
    public required string MachineName { get; init; }

    /// <summary>Název prostředí ASP.NET Core (Development / Production / ...).</summary>
    /// <example>Development</example>
    public required string Environment { get; init; }

    /// <summary>Verze kontraktu API.</summary>
    /// <example>v1</example>
    public required string Version { get; init; }

    /// <summary>Aktuální čas instance v UTC.</summary>
    /// <example>2026-10-12T12:00:00Z</example>
    public required DateTimeOffset UtcNow { get; init; }

    /// <summary>Doba běhu procesu – po restartu kontejneru se vynuluje.</summary>
    /// <example>01:23:45</example>
    public required TimeSpan Uptime { get; init; }

    /// <summary>Počet úkolů, které má tato instance právě v paměti.</summary>
    /// <example>3</example>
    public required int TodoCount { get; init; }
}
