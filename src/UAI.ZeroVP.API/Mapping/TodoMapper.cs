using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.DTO.Requests;
using UAI.ZeroVP.DTO.Responses;

namespace UAI.ZeroVP.API.Mapping;

/// <summary>
/// Převody mezi entitou datové vrstvy a přenosovými objekty API.
/// Mapování patří do API vrstvy – ta jediná zná obě strany.
/// </summary>
public static class TodoMapper
{
    /// <summary>Převede entitu na výstupní DTO (interní pole se zahodí).</summary>
    public static TodoItemDto ToDto(this TodoItem entity) => new()
    {
        Id = entity.Id,
        Title = entity.Title,
        Description = entity.Description,
        Priority = entity.Priority,
        IsCompleted = entity.IsCompleted,
        CreatedAtUtc = entity.CreatedAtUtc,
        CompletedAtUtc = entity.CompletedAtUtc,
        DueAtUtc = entity.DueAtUtc,
        UserId = entity.UserId
    };

    /// <summary>Vytvoří novou entitu z požadavku na založení úkolu.</summary>
    /// <param name="request">Data z těla požadavku.</param>
    /// <param name="nowUtc">Aktuální čas – předává se zvenčí kvůli testovatelnosti.</param>
    public static TodoItem ToEntity(this CreateTodoItemRequest request, DateTimeOffset nowUtc) => new()
    {
        Id = Guid.NewGuid(),
        Title = request.Title.Trim(),
        Description = NormalizeDescription(request.Description),
        Priority = request.Priority,
        IsCompleted = false,
        CreatedAtUtc = nowUtc,
        CompletedAtUtc = null,
        DueAtUtc = request.DueAtUtc?.ToUniversalTime(),
        UserId = request.UserId.Trim(),
        UpdatedAtUtc = nowUtc
    };

    /// <summary>
    /// Vytvoří týdenní řadu úkolů: první výskyt a <c>RepeatCount</c> dalších,
    /// každý o přesně 7 dní později. Výskyty jsou samostatné, navzájem nezávislé úkoly.
    /// </summary>
    /// <param name="request">Validovaná data z těla požadavku.</param>
    /// <param name="nowUtc">Aktuální čas – předává se zvenčí kvůli testovatelnosti.</param>
    public static IReadOnlyList<TodoItem> ToEntities(this RepeatTodoItemRequest request, DateTimeOffset nowUtc)
    {
        var firstDueAtUtc = (request.FirstDueAtUtc
            ?? throw new ArgumentException("FirstDueAtUtc je povinné.", nameof(request))).ToUniversalTime();
        var title = request.Title.Trim();
        var description = NormalizeDescription(request.Description);
        var userId = request.UserId.Trim();

        return Enumerable.Range(0, request.RepeatCount + 1)
            .Select(n => new TodoItem
            {
                Id = Guid.NewGuid(),
                Title = title,
                Description = description,
                Priority = request.Priority,
                IsCompleted = false,
                CreatedAtUtc = nowUtc,
                CompletedAtUtc = null,
                DueAtUtc = firstDueAtUtc.AddDays(7 * n),
                UserId = userId,
                UpdatedAtUtc = nowUtc
            })
            .ToList();
    }

    /// <summary>
    /// Promítne data z požadavku do existující entity a vrátí její novou instanci.
    /// Hlídá i přechod stavu dokončení, aby <c>CompletedAtUtc</c> odpovídal příznaku.
    /// </summary>
    /// <param name="request">Data z těla požadavku na aktualizaci úkolu.</param>
    /// <param name="entity">Původní neměnná entita úkolu.</param>
    /// <param name="nowUtc">Aktuální čas v UTC.</param>
    /// <returns>Nová instance entity s aplikovanými hodnotami.</returns>
    public static TodoItem ApplyTo(this UpdateTodoItemRequest request, TodoItem entity, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(entity);

        return (entity with
        {
            Title = request.Title.Trim(),
            Description = NormalizeDescription(request.Description),
            Priority = request.Priority,
            DueAtUtc = request.DueAtUtc?.ToUniversalTime(),
            UserId = request.UserId.Trim()
        }).SetCompletionState(request.IsCompleted, nowUtc);
    }

    /// <summary>Vrátí kopii entity s novým příznakem dokončení a dopočítaným časem dokončení.</summary>
    /// <param name="entity">Původní neměnná entita úkolu.</param>
    /// <param name="isCompleted">Nový příznak dokončení.</param>
    /// <param name="nowUtc">Aktuální čas v UTC.</param>
    /// <returns>Nová instance entity se změněným stavem dokončení.</returns>
    public static TodoItem SetCompletionState(this TodoItem entity, bool isCompleted, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(entity);

        DateTimeOffset? completedAtUtc = entity.CompletedAtUtc;
        if (isCompleted && !entity.IsCompleted)
        {
            completedAtUtc = nowUtc;
        }
        else if (!isCompleted)
        {
            completedAtUtc = null;
        }

        return entity with
        {
            IsCompleted = isCompleted,
            CompletedAtUtc = completedAtUtc,
            UpdatedAtUtc = nowUtc
        };
    }

    /// <summary>Ořízne popis; prázdný nebo jen z mezer uloží jako <c>null</c>.</summary>
    private static string? NormalizeDescription(string? description) =>
        string.IsNullOrWhiteSpace(description) ? null : description.Trim();
}
