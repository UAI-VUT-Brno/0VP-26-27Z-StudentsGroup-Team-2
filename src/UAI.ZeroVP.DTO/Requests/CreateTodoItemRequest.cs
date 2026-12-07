using System.ComponentModel.DataAnnotations;
using UAI.ZeroVP.DTO.Enums;

namespace UAI.ZeroVP.DTO.Requests;

/// <summary>
/// Vstup pro vytvoření nového úkolu (HTTP POST /api/todos).
/// Validační atributy vyhodnocuje ASP.NET Core automaticky díky <c>[ApiController]</c>.
/// </summary>
public sealed record CreateTodoItemRequest
{
    /// <summary>
    /// Krátký název úkolu. Povinný, 1–200 znaků.
    /// <para>
    /// Záměrně bez klíčového slova <c>required</c>: to vynucuje už deserializace JSON,
    /// takže úplně chybějící pole by skončilo chybou deserializace a hláška
    /// z <c>[Required]</c> by se ke klientovi nikdy nedostala.
    /// </para>
    /// </summary>
    /// <example>Dokončit semestrální projekt</example>
    [Required(AllowEmptyStrings = false, ErrorMessage = "Název úkolu je povinný.")]
    [StringLength(200, MinimumLength = 1, ErrorMessage = "Název musí mít 1 až 200 znaků.")]
    public string Title { get; init; } = string.Empty;

    /// <summary>Volitelný popis, maximálně 1000 znaků.</summary>
    /// <example>Doplnit OpenAPI dokumentaci a otestovat ve Swagger UI.</example>
    [StringLength(1000, ErrorMessage = "Popis smí mít nejvýše 1000 znaků.")]
    public string? Description { get; init; }

    /// <summary>Priorita úkolu. Výchozí hodnota je <see cref="TodoPriority.Normal"/>.</summary>
    /// <example>Normal</example>
    [EnumDataType(typeof(TodoPriority), ErrorMessage = "Neplatná hodnota priority.")]
    public TodoPriority Priority { get; init; } = TodoPriority.Normal;

    /// <summary>
    /// Optional due date. Any offset is accepted and stored as UTC; <c>null</c> means no due date.
    /// </summary>
    /// <example>2026-12-20T09:00:00Z</example>
    public DateTimeOffset? DueAtUtc { get; init; }

    /// <summary>Identifikátor uživatele, kterému úkol patří. Povinný, 1–200 znaků.</summary>
    /// <example>jan.novak</example>
    [Required(AllowEmptyStrings = false, ErrorMessage = "Identifikátor uživatele je povinný.")]
    [StringLength(200, MinimumLength = 1, ErrorMessage = "Identifikátor uživatele musí mít 1 až 200 znaků.")]
    public string UserId { get; init; } = string.Empty;
}
