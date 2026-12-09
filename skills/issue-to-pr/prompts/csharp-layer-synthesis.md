# Prompt: synthesise one production or docs tier

Used by: `csharp-developer` (Stage 3a for `DTO`, `Data`, `API`; Stage 3b for `Docs`; Stage 5 for `src/`/`Docs` review fixes).
The orchestrator replaces every `{{...}}` placeholder before sending.

---

Implement tier **{{tier}}** (`DTO`, `Data`, `API`, or `Docs`) of the Execution Plan for issue **#{{issue_number}} – {{issue_title}}**.
Change only the files listed for this tier. (`UnitTests` is implemented separately by `test-engineer` — never edit `tests/`.)

## Execution Plan

{{execution_plan}}

## Rules & Constitution

{{soul_md}}

{{rules_dotnet_architecture}}

## Isolated build output of the previous tier

```text
{{previous_build_output}}
```

(In Stage 3a, each production `.csproj` is built in isolation after your edit and must succeed with 0 errors and 0 new warnings before moving to the next tier.)

## Reviewer findings to address

{{review_findings}}

(`none` in Stage 3.)

## Order of work

Production synthesis is strictly **bottom-up**, following the project references:

```text
DTO  ->  Data  ->  API        (Stage 3a, isolated .csproj builds)
Docs                          (Stage 3b, alongside independent UnitTests)
```

Before writing, read every file you are going to change and the files of the tier directly below that you consume.

## Checklist per tier

Go through the list for your tier and tick every item before you return.

### DTO (`src/UAI.ZeroVP.DTO/`)

- [ ] Records/properties added with `/// <summary>` and `<example>` where neighbouring properties use it.
- [ ] Input rules expressed as DataAnnotations on the request DTO (not as `if` checks in a controller).
- [ ] No reference to `Data` or `API`; no internal fields (`UpdatedAtUtc`) exposed in `TodoItemDto`.
- [ ] New optional fields are nullable or have a default, so old clients keep working.

### Data (`src/UAI.ZeroVP.Data/`)

- [ ] New `TodoItem` property uses `{ get; init; }` and has an English XML comment (no `ICloneable` / `Clone()`).
- [ ] New or changed `ITodoRepository` method: `ValueTask` / `ValueTask<T>`, `CancellationToken cancellationToken = default` last, complete XML comments including `<exception>`,
      implemented directly with `async` / `await` in `InMemoryTodoRepository` (no generic `MutateAsync<T>` / `ReadAsync<T>` wrappers or manual `new ValueTask<T>(...)`).
- [ ] Repository stores immutable `TodoItem` instances without cloning, rejects `Guid.Empty` (`ArgumentException`), sorts explicitly via `OrderByDescending` / `ThenBy`, and changes `_items` only under the storage lock (disk first, then memory; no `ConcurrentDictionary`).
- [ ] Time from the injected `TimeProvider`; seed data still has exactly 18 items.
- [ ] JSON persistence deserializes `List<TodoItem>` and fails fast with `JsonException` on corrupted/invalid files without overwriting them (no `List<TodoItem?>` or legacy `userId` backfill).

### API (`src/UAI.ZeroVP.API/`)

- [ ] `TodoMapper`: `ToDto`, `ToEntity`, `ToEntities`, `ApplyTo` each handle the new field deliberately (`ApplyTo` and `SetCompletionState` use `with` expressions for immutable `TodoItem` updates); time via `nowUtc`.
- [ ] Controller action: `[ProducesResponseType]` for every status, `<param>` and `<response code>` docs,
      `{id:guid}` route constraint, `CancellationToken` passed to the repository.
- [ ] 404 via `NotFoundTodo(id)`, 201 via `CreatedAtRoute(nameof(GetById), ...)`; never return entities.
- [ ] MCP tool (if planned): `[McpServerTool(Name = "snake_case", ReadOnly = true)]`, `[Description]` on method and every parameter,
      returns `TodoItemDto`, throws `McpException` with the id for a missing task.
- [ ] No `using UAI.ZeroVP.Data.InMemory` in controllers or MCP tools.

### Docs (`README.md`, `src/UAI.ZeroVP.API/UAI.ZeroVP.API.http`)

- [ ] `README.md` (Czech) section *Endpointy* or *MCP Server* describes the new/changed contract and matches actual route, parameter names and types.
- [ ] `.http` file has a runnable example request for every new/changed endpoint (including valid and invalid validation cases where appropriate).

## Common pitfalls (check them explicitly)

| Pitfall | Symptom | Prevention |
| ----- | ----- | ----- |
| Property omitted in `TodoMapper` `with`-expression update | Value reverts or is lost on PUT/complete | Handle the property across `ToDto`, `ToEntity`, `ToEntities`, and `ApplyTo` |
| Missing XML comment on a public member | `CS1591` warning = failed build | Comment every public type/member you add |
| `DateTimeOffset.UtcNow` in `src/` | Non-deterministic tests / review rejection | Use `TimeProvider` / `nowUtc` |
| File saved without BOM | Diacritics broken, release gate fails | New `.cs` files start with UTF-8 BOM |
| Wrong status code (`200` instead of `201`/`204`) | Independent tests fail | Follow the HTTP contract table |

## Output

Return the tier report defined in `agents/csharp-developer.md`.
