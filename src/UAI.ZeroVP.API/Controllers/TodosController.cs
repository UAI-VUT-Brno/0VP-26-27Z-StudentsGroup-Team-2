using Microsoft.AspNetCore.Mvc;
using UAI.ZeroVP.API.Mapping;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.DTO.Requests;
using UAI.ZeroVP.DTO.Responses;

namespace UAI.ZeroVP.API.Controllers;

/// <summary>
/// REST rozhraní nad seznamem úkolů.
/// Kontroler zná pouze rozhraní <see cref="ITodoRepository"/> – nikoli to,
/// že za ním stojí paměťové úložiště.
/// </summary>
[ApiController]
[Route("api/todos")]
[Produces("application/json")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
public sealed class TodosController : ControllerBase
{
    private readonly ITodoRepository _repository;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<TodosController> _logger;

    /// <summary>Vytvoří kontroler se závislostmi z DI kontejneru.</summary>
    /// <param name="repository">Úložiště úkolů.</param>
    /// <param name="timeProvider">Zdroj času v UTC.</param>
    /// <param name="logger">Logger kontroleru.</param>
    /// <exception cref="ArgumentNullException">Některá z povinných závislostí je <c>null</c>.</exception>
    public TodosController(ITodoRepository repository, TimeProvider timeProvider, ILogger<TodosController> logger)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _repository = repository;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Vrátí seznam úkolů, volitelně filtrovaný podle stavu dokončení a uživatele („Moje úkoly“).</summary>
    /// <param name="isCompleted">Filtr <c>true</c>/<c>false</c>; vynechání znamená bez filtru.</param>
    /// <param name="userId">Identifikátor uživatele; vrátí jen jeho úkoly. Vynechání znamená úkoly všech uživatelů.</param>
    /// <param name="cancellationToken">Token pro zrušení operace.</param>
    /// <response code="200">Seznam úkolů seřazený podle priority a data vzniku.</response>
    /// <response code="500">Neočekávaná chyba serveru (<see cref="ProblemDetails"/>).</response>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<TodoItemDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<TodoItemDto>>> GetAll(
        [FromQuery] bool? isCompleted,
        [FromQuery] string? userId,
        CancellationToken cancellationToken)
    {
        TodoStatus? status = TodoStatusMapping.FromIsCompleted(isCompleted);

        IReadOnlyList<TodoItem> items;
        if (!string.IsNullOrWhiteSpace(userId))
        {
            items = await _repository.GetByUserIdAsync(userId.Trim(), status, cancellationToken);
        }
        else if (status is null)
        {
            items = await _repository.GetAllAsync(cancellationToken);
        }
        else
        {
            items = await _repository.GetByStatusAsync(status.Value, cancellationToken);
        }

        return Ok(items.Select(item => item.ToDto()).ToList());
    }

    /// <summary>Vrátí jeden úkol podle identifikátoru.</summary>
    /// <param name="id">Jednoznačný identifikátor úkolu.</param>
    /// <param name="cancellationToken">Token pro zrušení operace.</param>
    /// <response code="200">Nalezený úkol.</response>
    /// <response code="404">Úkol se zadaným identifikátorem neexistuje.</response>
    /// <response code="500">Neočekávaná chyba serveru (<see cref="ProblemDetails"/>).</response>
    [HttpGet("{id:guid}", Name = nameof(GetById))]
    [ProducesResponseType(typeof(TodoItemDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TodoItemDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var item = await _repository.GetByIdAsync(id, cancellationToken);
        if (item is null)
        {
            return NotFoundTodo(id);
        }

        return Ok(item.ToDto());
    }

    // <param name="request"> musí být poslední: generátor OpenAPI (.NET 10) zapíše popis každého
    // <param>, který nenajde mezi parametry operace (i CancellationToken), do popisu těla požadavku.
    /// <summary>Založí nový úkol.</summary>
    /// <param name="cancellationToken">Token pro zrušení operace.</param>
    /// <param name="request">Data pro vytvoření nového úkolu.</param>
    /// <response code="201">Úkol byl vytvořen; hlavička <c>Location</c> odkazuje na nový zdroj.</response>
    /// <response code="400">Vstupní data neprošla validací.</response>
    /// <response code="500">Neočekávaná chyba serveru (<see cref="ProblemDetails"/>).</response>
    [HttpPost]
    [ProducesResponseType(typeof(TodoItemDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<TodoItemDto>> Create(
        [FromBody] CreateTodoItemRequest request,
        CancellationToken cancellationToken)
    {
        var entity = request.ToEntity(_timeProvider.GetUtcNow());
        var created = await _repository.AddAsync(entity, cancellationToken);

        _logger.LogInformation("Vytvořen úkol {TodoId} ({Title}).", created.Id, created.Title);

        return CreatedAtRoute(nameof(GetById), new { id = created.Id }, created.ToDto());
    }

    /// <summary>Vytvoří týdenní řadu opakujících se úkolů.</summary>
    /// <param name="cancellationToken">Token pro zrušení operace.</param>
    /// <param name="request">Data pro vytvoření série úkolů včetně prvního termínu a počtu opakování.</param>
    /// <response code="201">Řada úkolů byla vytvořena; hlavička <c>Location</c> odkazuje na seznam úkolů.</response>
    /// <response code="400">Vstupní data neprošla validací.</response>
    /// <response code="500">Neočekávaná chyba serveru (<see cref="ProblemDetails"/>).</response>
    [HttpPost("repeat")]
    [ProducesResponseType(typeof(IReadOnlyList<TodoItemDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IReadOnlyList<TodoItemDto>>> Repeat(
        [FromBody] RepeatTodoItemRequest request,
        CancellationToken cancellationToken)
    {
        var entities = request.ToEntities(_timeProvider.GetUtcNow());
        var created = await _repository.AddRangeAsync(entities, cancellationToken);

        _logger.LogInformation("Vytvořeno {Count} opakovaných úkolů.", created.Count);

        var dtos = created.Select(item => item.ToDto()).ToList();
        return CreatedAtAction(nameof(GetAll), dtos);
    }

    /// <summary>Přepíše existující úkol novými hodnotami.</summary>
    /// <param name="id">Jednoznačný identifikátor úkolu.</param>
    /// <param name="cancellationToken">Token pro zrušení operace.</param>
    /// <param name="request">Nová data pro úplnou aktualizaci úkolu.</param>
    /// <response code="200">Úkol byl nalezen a aktualizován.</response>
    /// <response code="400">Vstupní data neprošla validací (<see cref="ValidationProblemDetails"/>).</response>
    /// <response code="404">Úkol se zadaným identifikátorem neexistuje – není co aktualizovat (<see cref="ProblemDetails"/>).</response>
    /// <response code="500">Neočekávaná chyba serveru (<see cref="ProblemDetails"/>).</response>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(TodoItemDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TodoItemDto>> Update(
        Guid id,
        [FromBody] UpdateTodoItemRequest request,
        CancellationToken cancellationToken)
    {
        var entity = await _repository.GetByIdAsync(id, cancellationToken);
        if (entity is null)
        {
            return NotFoundTodo(id);
        }

        var updatedEntity = request.ApplyTo(entity, _timeProvider.GetUtcNow());

        bool updated = await _repository.UpdateAsync(updatedEntity, cancellationToken);
        if (updated is false)
        {
            return NotFoundTodo(id);
        }

        return Ok(updatedEntity.ToDto());
    }

    /// <summary>Označí úkol za dokončený.</summary>
    /// <param name="id">Jednoznačný identifikátor úkolu.</param>
    /// <param name="cancellationToken">Token pro zrušení operace.</param>
    /// <response code="200">Úkol byl nalezen a označen jako dokončený.</response>
    /// <response code="404">Úkol se zadaným identifikátorem neexistuje – není co dokončit (<see cref="ProblemDetails"/>).</response>
    /// <response code="500">Neočekávaná chyba serveru (<see cref="ProblemDetails"/>).</response>
    [HttpPost("{id:guid}/complete")]
    [ProducesResponseType(typeof(TodoItemDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TodoItemDto>> Complete(Guid id, CancellationToken cancellationToken)
    {
        var entity = await _repository.GetByIdAsync(id, cancellationToken);
        if (entity is null)
        {
            return NotFoundTodo(id);
        }

        var completedEntity = entity.SetCompletionState(isCompleted: true, _timeProvider.GetUtcNow());

        bool updated = await _repository.UpdateAsync(completedEntity, cancellationToken);
        if (updated is false)
        {
            return NotFoundTodo(id);
        }

        return Ok(completedEntity.ToDto());
    }

    /// <summary>Smaže úkol.</summary>
    /// <param name="id">Jednoznačný identifikátor úkolu.</param>
    /// <param name="cancellationToken">Token pro zrušení operace.</param>
    /// <response code="204">Úkol byl nalezen a smazán.</response>
    /// <response code="404">Úkol se zadaným identifikátorem neexistuje – není co smazat (<see cref="ProblemDetails"/>).</response>
    /// <response code="500">Neočekávaná chyba serveru (<see cref="ProblemDetails"/>).</response>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        bool deleted = await _repository.DeleteAsync(id, cancellationToken);
        if (deleted is false)
        {
            return NotFoundTodo(id);
        }

        _logger.LogInformation("Smazán úkol {TodoId}.", id);

        return NoContent();
    }

    /// <summary>Jednotná odpověď 404 ve formátu ProblemDetails.</summary>
    private ObjectResult NotFoundTodo(Guid id) => Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Úkol nenalezen",
        detail: $"Úkol s identifikátorem {id} neexistuje.");
}
