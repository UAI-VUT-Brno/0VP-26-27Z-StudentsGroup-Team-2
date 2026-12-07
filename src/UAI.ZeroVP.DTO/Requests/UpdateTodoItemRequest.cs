using System.ComponentModel.DataAnnotations;
using UAI.ZeroVP.DTO.Enums;

namespace UAI.ZeroVP.DTO.Requests;

/// <summary>
/// Vstup pro úplnou aktualizaci úkolu (HTTP PUT /api/todos/{id}).
/// Jde o "full update" – neposlané hodnoty se přepíší výchozími.
/// </summary>
public sealed record UpdateTodoItemRequest
{
    /// <summary>
    /// Krátký název úkolu. Povinný, 1–200 znaků.
    /// <para>
    /// Bez klíčového slova <c>required</c> ze stejného důvodu jako
    /// u <see cref="CreateTodoItemRequest.Title"/>.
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

    /// <summary>Priorita úkolu.</summary>
    /// <example>High</example>
    [EnumDataType(typeof(TodoPriority), ErrorMessage = "Neplatná hodnota priority.")]
    public TodoPriority Priority { get; init; } = TodoPriority.Normal;

    /// <summary>Příznak dokončení úkolu.</summary>
    /// <example>true</example>
    public bool IsCompleted { get; init; }

    /// <summary>
    /// Optional due date. Any offset is accepted and stored as UTC; <c>null</c> (or a missing field)
    /// clears an existing due date, because PUT is a full update.
    /// </summary>
    /// <example>2026-12-20T09:00:00Z</example>
    public DateTimeOffset? DueAtUtc { get; init; }

    /// <summary>Identifikátor uživatele, kterému úkol patří. Povinný, 1–200 znaků.</summary>
    /// <example>jan.novak</example>
    [Required(AllowEmptyStrings = false, ErrorMessage = "Identifikátor uživatele je povinný.")]
    [StringLength(200, MinimumLength = 1, ErrorMessage = "Identifikátor uživatele musí mít 1 až 200 znaků.")]
    public string UserId { get; init; } = string.Empty;
}
