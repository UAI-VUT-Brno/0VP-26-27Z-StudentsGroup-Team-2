# .NET 10 architecture rules for UAI.ZeroVP

These rules describe how the code in this repository is actually built.
Every subagent that reads or writes C# must follow them. When an issue contradicts a rule,
the issue wins only if it says so explicitly. Otherwise follow the rule and mention the conflict in the PR.

## 1. Projects and dependency direction

| Project | Folder | Contains | May reference |
| ----- | ----- | ----- | ----- |
| `UAI.ZeroVP.DTO` | `src/UAI.ZeroVP.DTO/` | Public request/response records (`Requests/`, `Responses/`) and `TodoPriority` (`Enums/`). DataAnnotations only. | nothing |
| `UAI.ZeroVP.Data` | `src/UAI.ZeroVP.Data/` | Entity `Entities/TodoItem.cs`, contracts `Abstractions/ITodoRepository.cs` & `TodoStatus.cs`, implementation `InMemory/InMemoryTodoRepository.cs` & `TodoStorageHostedService.cs`, DI registration `DependencyInjection/DataServiceCollectionExtensions.cs` | `DTO` |
| `UAI.ZeroVP.API` | `src/UAI.ZeroVP.API/` | `Program.cs`, `Runtime/`, `Controllers/`, `Mapping/TodoMapper.cs`, `Mcp/TodoMcpTools.cs`, `Middleware/` | `DTO`, `Data` |
| `UAI.ZeroVP.UnitTests` | `tests/UAI.ZeroVP.UnitTests/` | xUnit tests organized in `Controllers/`, `Data/`, `Mapping/`, `Mcp/`, `Middleware/`, `Fixtures/` (Moq, FluentAssertions, `Microsoft.AspNetCore.Mvc.Testing`) | `API`, `Data` |

The dependency chain is one-way: `DTO` ← `Data` ← `API` ← `UnitTests`. Implementation order follows it: `DTO` → `Data` → `API` → `UnitTests`.

Forbidden:

- a `ProjectReference` from `DTO` to anything, or from `Data` to `API`;
- flat `.cs` files beside `.csproj` (except `Program.cs`; transitional root layout in `DTO`/`UnitTests` allowed only until `0VP-T2-32` merges), or namespaces that do not follow folders (e.g. `UAI.ZeroVP.DTO.Requests`) after `0VP-T2-32`;
- a new project or a new NuGet package unless the issue asks for it;
- `using UAI.ZeroVP.Data.InMemory` in controllers or MCP tools. They talk to the store only through `ITodoRepository`;
- `NullLogger<T>.Instance` fallback, nullable DI defaults, or synchronous file I/O in production constructors in `src/` (validate every dependency via `ArgumentNullException.ThrowIfNull(...)` and resolve required services via `GetRequiredService<T>()`).

Constructor dependencies:

| Class | Injected services |
| ----- | ----- |
| `TodosController` | `ITodoRepository`, `TimeProvider`, `ILogger<TodosController>` |
| `InfoController` | `ITodoRepository`, `IHostEnvironment`, `TimeProvider`, `ApplicationRuntimeInfo`, `IConfiguration` (non-nullable; transitional `IConfiguration?` until `0VP-T2-35`) |
| `TodoMcpTools` | `ITodoRepository` |

Do not add other dependencies to these classes unless the issue requires them.
Services are registered in `Program.cs` (`TimeProvider.System` as a singleton) and in `AddInMemoryTodoData`.
The repository is a **singleton** on purpose because the data lives in the instance. Never change it to scoped or transient.

## 2. Adding or changing a `TodoItem` property

A new field must flow through every layer. Missing one step compiles fine and silently loses data,
so check the whole list:

1. `TodoItem` in `src/UAI.ZeroVP.Data/Entities/TodoItem.cs`: keep `TodoItem` as a non-sealed immutable `public record TodoItem` with `{ get; init; }` on every property (no `IComparable<TodoItem>`: the returned order is defined only in `InMemoryTodoRepository.ToSortedList` — `Priority` descending, then `CreatedAtUtc` ascending, then `Id`); do not implement `ICloneable` or `Clone()` extension methods; add any new property with an English XML doc comment.
2. `TodoItemDto`: add it if clients should see it. Keep internal fields such as `UpdatedAtUtc` out of the DTO.
3. Request DTOs (`Requests/CreateTodoItemRequest.cs`, `Requests/UpdateTodoItemRequest.cs`, `Requests/RepeatTodoItemRequest.cs`): add writable fields (including optional `DueAtUtc` on `CreateTodoItemRequest` and `UpdateTodoItemRequest`) with DataAnnotations validation. Every task has an owner: `TodoItem.UserId` is `required string` and `UserId` carries `[Required]` on all three request DTOs (missing `userId` → `400`).
4. `TodoMapper` in `src/UAI.ZeroVP.API/Mapping/TodoMapper.cs`:
   - `ToDto` (entity → DTO),
   - `ToEntity` (`CreateTodoItemRequest` → entity),
   - `ToEntities` (`RepeatTodoItemRequest` → weekly series),
   - `ApplyTo` (`UpdateTodoItemRequest` → returns a new `TodoItem` via C# `with` expression; same for `SetCompletionState`).

   Decide for each method whether the field is set, copied or left alone, and test that decision.
5. Fail-fast JSON persistence (`Todo:StorageFilePath`): deserialize `List<TodoItem>` directly (no nullable `List<TodoItem?>` elements and no runtime legacy `UserId` `"team"` backfill). Start from scratch (seeding if enabled) only when the storage file does not exist (`FileNotFoundException` / `DirectoryNotFoundException`); when an existing file is malformed or contains `null`, empty/whitespace `UserId`, `Guid.Empty`, or duplicate `Id`s, throw `JsonException` (Fail-Fast) without overwriting the corrupted file. New optional properties added in future features must be nullable or have a safe default.
6. Sample data (`InMemoryTodoRepository.Seed()`): do not add or remove seeded tasks.
   Tests rely on exactly **18** seeded items (`SeededItemCount` in two test classes, plus `McpServerIntegrationTests`).
   Give existing seeded items a value for the new field only if the issue needs it.

## 3. Time

- Controllers take the current time from `_timeProvider.GetUtcNow()`. Never use `DateTimeOffset.UtcNow` or `DateTime.Now` in `src/`.
- `TodoMapper` methods receive the time as a `DateTimeOffset nowUtc` parameter. They never read a clock.
- `InMemoryTodoRepository` uses its injected `TimeProvider`.
- Tests pass a fixed clock (for example the private `FixedTimeProvider` in `TodosControllerTests`) and assert exact timestamps.

## 4. XML documentation (`CS1591`)

All three `src/` projects set `<GenerateDocumentationFile>true</GenerateDocumentationFile>`.
The XML comments feed the OpenAPI document and Swagger UI.

- Every public type, constructor, method, property and enum member needs `/// <summary>`.
- Controller actions also need `<param>` for each parameter and `<response code="...">` for each status code.
- DTO properties use `<example>` where the existing ones do.
- A missing comment shows up as warning `CS1591`. The solution builds with **zero warnings** today, so a new warning counts as a failed build in Stage 4.
- Write new comments in English. Do not translate or rewrite existing Czech comments.

## 5. REST controllers

Follow `src/UAI.ZeroVP.API/Controllers/TodosController.cs`:

- `[ApiController]`, `[Route("api/todos")]`, `[Produces("application/json")]`, `[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]`, `sealed` class.
- Never inspect `Assembly.GetExecutingAssembly()` or `Process.GetCurrentProcess()` in controllers; read the API version once from configuration (`Api:Version`, default `"v1"`) and share it between the OpenAPI document and `/api/info`, compute `Uptime` via `TimeProvider` and `ApplicationRuntimeInfo`, and return no process id (`InstanceId` falls back to `Environment.MachineName`) *(transitional `ProcessId` allowed until `0VP-T2-35` merges)*.
- Route ids use the constraint `{id:guid}`.
- Each action declares every status it can return with `[ProducesResponseType]`.
- Accept `CancellationToken cancellationToken` as the last parameter and pass it to the repository.
- Write readable async branching: do not write `!await ...` inside `if (...)` or inline ternary `return await ... ? ... : ...`; assign the awaited result to a variable (`bool deleted = await ...; if (deleted is false)`).
- Map with the `TodoMapper` extension methods. Never return entities.
- `POST` that creates one resource returns `CreatedAtRoute(nameof(GetById), new { id }, dto)`.
- Errors use RFC 9457 problem responses. `Program.cs` already calls `AddProblemDetails()`, `UseExceptionHandler()` and `UseStatusCodePages()`.
  - 404: reuse the private helper `NotFoundTodo(id)`, which returns `Problem(...)` → `ProblemDetails`.
  - 400: validation is automatic through `[ApiController]` and DataAnnotations → `ValidationProblemDetails`. Put input rules on the DTO, not in `if` checks in the action.
- Enums are serialised as strings (`JsonStringEnumConverter` in `Program.cs`).

## 6. MCP tools

Follow `src/UAI.ZeroVP.API/Mcp/TodoMcpTools.cs`. The MCP server at `/mcp` is **read-only by design** and has no authentication.

- Gate `app.MapMcp("/mcp")` behind `Mcp:Enabled` (`app.Configuration.GetValue("Mcp:Enabled", app.Environment.IsDevelopment())`, `false` in Production `appsettings.json` and `true` in Development / `McpTestFixture`).
- The class carries `[McpServerToolType]` and is registered with `.WithTools<TodoMcpTools>()` in `Program.cs`.
- Each tool is `[McpServerTool(Name = "snake_case_name", ReadOnly = true)]` with a `[Description]` on the method and on every parameter.
- Tools return the same DTOs as the REST API (`TodoItemDto`), never entities.
- A missing task throws `McpException` with a message that contains the id. The client then receives a result with `IsError = true`.
- Do not add a tool that writes data unless the issue explicitly asks for one.
- `McpServerIntegrationTests` asserts the exact number of published tools. Adding a tool means updating that test.

## 7. Repository and concurrency

- `ITodoRepository` methods return `ValueTask` / `ValueTask<T>` (avoiding `Task.FromResult` allocations on synchronous paths), take `CancellationToken cancellationToken = default` as the last parameter, and carry complete `<exception cref="...">` XML documentation (`ArgumentNullException`, `ArgumentException`, `ArgumentOutOfRangeException`, `InvalidOperationException`, `OperationCanceledException`, `JsonException`, `IOException`).
- Expose parameterless `GetAllAsync(CancellationToken)`, `GetByStatusAsync(TodoStatus, CancellationToken)` and `GetByUserIdAsync(string userId, TodoStatus? status = null, CancellationToken)` with non-nullable `userId` and pure discriminated-union enum `TodoStatus { Open, Closed }` in `src/UAI.ZeroVP.Data/Abstractions/TodoStatus.cs` (no `All` enum member — "enumerator is not a filter"; `null` means no status filter; no `TodoQueryFilter`). Controllers and MCP tools map the `?isCompleted=` query parameter explicitly via `TodoStatusMapping` (*absent → `null`*, `true → Closed`, `false → Open`).
- Every method that accepts a `CancellationToken` calls `ThrowIfCancellationRequested()` and passes it to all I/O. Compare `UserId` with `StringComparer.Ordinal` (normalized on write, never `.Trim()` on read), avoid dense ternary one-liners in `GetByIdAsync`, and document its `null` result in `<returns>`.
- `InMemoryTodoRepository` keeps immutable `TodoItem` records in a `Dictionary<Guid, TodoItem>` guarded by the storage lock without cloning, implements `IDisposable` (`SemaphoreSlim`), performs no synchronous file I/O in its constructor, implements `ValueTask` / `ValueTask<T>` methods directly with `async` / `await` (taking the `SemaphoreSlim` storage lock for every access to `_items`, also when `_storageFilePath` is `null`, and using `await` for file persistence — no generic `MutateAsync<T>` / `ReadAsync<T>` wrappers or manual `new ValueTask<T>(...)`), rejects `Guid.Empty` (`ArgumentException`) on writes and duplicate JSON IDs (`JsonException`) on load, and sorts explicitly via `.OrderByDescending(item => item.Priority).ThenBy(item => item.CreatedAtUtc).ThenBy(item => item.Id)` in `ToSortedList`.
- Validate storage directory writability once at startup (`InitializeAsync`) instead of retrying `UnauthorizedAccessException` with `Task.Delay`. When `StorageFilePath` is configured, deserialize `List<TodoItem>` (no `List<TodoItem?>` or runtime `"team"` backfill), enforce Fail-Fast `JsonException` on corrupted/invalid files without overwriting them, and persist mutations write-through with an inter-process lock (`*.lock` + atomic `.tmp` replace).
- `TodoStorageHostedService` implements 2-method `IHostedService` (`StartAsync`/`StopAsync`) rather than 6-method `IHostedLifecycleService`, passes `CancellationToken`, and logs via `ILogger<TodoStorageHostedService>`.
- Every read and write of `_items` happens under the storage lock. A write persists "current items + the change" first and only then changes `_items`; never copy the whole store into a new collection. Concurrent updates of one task are last-writer-wins.
- `AddRangeAsync` is all-or-nothing: it checks every ID before anything is written.
- Optimistic concurrency (for example a `version` token and `409 Conflict`) is added only when an issue specifies it.
  Then compare the stored version under the same storage lock and return a `ProblemDetails` 409.
- A new method on `ITodoRepository` must be implemented in `InMemoryTodoRepository` and covered in `InMemoryTodoRepositoryTests`.

## 8. Tests

- Controller and MCP tool tests mock `ITodoRepository` with `new Mock<ITodoRepository>(MockBehavior.Strict)`.
  Every repository call the new code makes needs a matching `Setup`, otherwise the test throws `MockException`.
- Moq setups are expression trees and cannot use optional arguments. When a parameter is added to an
  `ITodoRepository` method, every existing `Setup`/`Verify` of that method must pass the new argument explicitly
  (for example `r.GetAllAsync(It.IsAny<CancellationToken>())` or `r.GetByUserIdAsync("alice", TodoStatus.Open, It.IsAny<CancellationToken>())`). Otherwise the build fails with `CS0854`.
  Search all of `tests/` for the method name before changing a signature.
- Repository tests use a real `InMemoryTodoRepository` (`SeedSampleData = false` unless the test needs the sample data).
- MCP end-to-end tests use the shared `McpTestFixture` (Kestrel on a dynamic port). Do not create a second fixture type.
- Name tests `Method_Scenario_ExpectedResult` and keep one behaviour per test.
- Never delete, skip (`Skip =`) or weaken an existing assertion to make the suite pass, unless the issue explicitly supersedes that prior contract (in which case update the affected tests to assert the new specification).

## 9. Files and encoding

- `.cs` files are UTF-8 **with BOM** (`.editorconfig`: `charset = utf-8-bom`). Without the BOM the compiler on Windows reads Czech diacritics with the ANSI code page.
- Indent with 4 spaces, 2 for `.json`, `.yml` and `.csproj`. Trim trailing whitespace and end files with a newline.
- `ImplicitUsings` and `Nullable` are enabled in all projects. Do not add `#nullable disable` or `!` suppressions to silence warnings.
- `README.md` is written in Czech. Document new endpoints in its *Endpointy* section and add an example request to `src/UAI.ZeroVP.API/UAI.ZeroVP.API.http`.
