# Prompt: adversarial semantic code review

Used by: `code-reviewer` (Stage 5, round `{{review_round}}` of 2).
The orchestrator replaces every `{{...}}` placeholder before sending.

---

Perform an adversarial, read-only semantic review (Round **{{review_round}} of 2**) of the changes for issue **#{{issue_number}} – {{issue_title}}**.
Do not create, edit or delete any file.

## GitHub Issue (source of truth)

```json
{{issue_json}}
```

## Execution Plan

{{execution_plan}}

## Rules & Constitution

{{soul_md}}

{{rules_dotnet_architecture}}

{{rules_git_workflow}}

## Commits & Diff (`main...HEAD`)

```text
{{git_log_main_head}}
```

```diff
{{git_diff_main_head}}
```

## Stage 4 Test Summary

```text
{{test_summary}}
```

## Previous Review Report

{{previous_review_report}}

(`none` on round 1.)

---

## Audit Passes

Inspect the diff and open the full affected files in `src/`, `tests/`, `README.md` and `src/UAI.ZeroVP.API/UAI.ZeroVP.API.http` before deciding on any pass.

### Pass 1 – Acceptance Criteria Traceability
- Extract every numbered criterion and checkbox from `{{issue_json}}`.
- For each criterion, locate the exact `src/` implementation (`file:line`) and the exact verifying test (`Class.Method`).
- Mark `MET` only if both implementation and test genuinely satisfy the full criterion (including edge cases and error codes). Mark `PARTIAL` or `MISSING` otherwise and log a `BLOCKING` finding.

### Pass 2 – Silent `.NET 10` & Domain Invariants
Verify every invariant that compiles cleanly even when violated:
- [ ] `TodoItem` is a non-sealed immutable `record` (no `IComparable<TodoItem>`; the order lives only in `ToSortedList`) with `{ get; init; }` on all properties (no `ICloneable` or `Clone()` extension); new properties have English XML docs.
- [ ] All four `TodoMapper` methods (`ToDto`, `ToEntity`, `ToEntities`, `ApplyTo`) handle new/optional fields (including `DueAtUtc` on `Create`/`Update`) explicitly and consistently, and `ApplyTo` / `SetCompletionState` return new `TodoItem` instances via `with` expressions; `UserId` is required on the entity and request DTOs.
- [ ] Time flows via `TimeProvider` / `nowUtc` — zero `DateTimeOffset.UtcNow` or `DateTime.Now` in `src/`.
- [ ] Production constructors in `src/` validate required dependencies via `ArgumentNullException.ThrowIfNull(...)`, never fall back to `NullLogger<T>.Instance` or nullable DI defaults, and perform no synchronous file I/O.
- [ ] Input validation uses DataAnnotations on DTOs (not manual `if` checks inside controller actions); internal fields (`UpdatedAtUtc`) stay out of `TodoItemDto`.
- [ ] REST actions use `{id:guid}`, pass `CancellationToken`, declare `[ProducesResponseType]` for every status code (including `500 ProblemDetails` on touched controllers), return `CreatedAtRoute` (201) / `NotFoundTodo(id)` (404) / RFC 9457 `ProblemDetails`, avoid `!await` in `if` and inline ternary `return await ... ? ... : ...`, never call `Assembly.GetExecutingAssembly()` or `Process.GetCurrentProcess()`, read the API version once (`Api:Version`, shared with OpenAPI) without returning a process id *(transitional `ProcessId` allowed until `0VP-T2-35` merges)*, and never reference `UAI.ZeroVP.Data.InMemory`.
- [ ] MCP tools (if touched) stay `[McpServerTool(..., ReadOnly = true)]` with `[Description]` on method and every parameter, return DTOs, and throw `McpException` containing the id on missing items; `Program.cs` (if touched) gates `/mcp` behind `Mcp:Enabled`.
- [ ] `ITodoRepository` / `InMemoryTodoRepository` (if touched) use `ValueTask`/`ValueTask<T>` with direct `async`/`await` (no generic `MutateAsync<T>`/`ReadAsync<T>` wrappers or manual `new ValueTask<T>(...)`), carry complete `<exception>` XML docs, expose `GetAllAsync` / `GetByStatusAsync(TodoStatus)` / `GetByUserIdAsync(string userId, TodoStatus? status = null)` with `TodoStatus { Open, Closed }` and no `All` enum member (no `TodoQueryFilter`), validate `Guid.Empty` and duplicate JSON IDs, sort explicitly via `OrderByDescending`/`ThenBy`, use every accepted `CancellationToken`, document the `null` result of `GetByIdAsync`, use `StringComparer.Ordinal`, implement `IDisposable`, check storage directory writability at startup (`InitializeAsync`) without `Task.Delay` over `UnauthorizedAccessException`, enforce Fail-Fast `JsonException` on `List<TodoItem>` without corrupted-file overwrite or legacy `"team"` `userId` backfill, persist write-through with inter-process locking when `StorageFilePath` is set, store immutable `TodoItem` instances without cloning, keep every `_items` access under the storage lock, disk first then memory, `AddRangeAsync` checks all IDs before writing (no `ConcurrentDictionary`, no full-store copies), and keep **18** seeded items; `TodoStorageHostedService` uses 2-method `IHostedService` *(subject to Transitional windows in `SOUL.md` §5)*.
- [ ] Public members carry complete English XML documentation (`/// <summary>`, `<param>`, `<response code>`, `<example>` where neighbouring properties have it); existing Czech comments were not overwritten.

### Pass 3 – Test Quality & Anti-Cheat
- [ ] DTO DataAnnotations (`[Required]`, `[StringLength]`, `[Range]`, etc.) are actively tested via `Validator.TryValidateObject(..., validateAllProperties: true)` or integration HTTP calls.
- [ ] Controller and MCP unit tests use `new Mock<ITodoRepository>(MockBehavior.Strict)` with explicit arguments in `Setup`/`Verify`.
- [ ] Happy path, validation errors (400), missing resources (404), immutable round-trip / Fail-Fast edge cases, and issue edge cases are all asserted meaningfully (no tautological assertions like `true.Should().BeTrue()`).
- [ ] Zero existing tests or assertions were deleted, skipped (`Skip =`) or weakened without explicit contract-superseding justification in the issue.

### Pass 4 – Documentation & Hygiene
- [ ] If a public REST or MCP contract changed, Czech `README.md` (*Endpointy* / *MCP Server*) and `src/UAI.ZeroVP.API/UAI.ZeroVP.API.http` accurately match the actual routes, query/body parameter names, constraints and status codes.
- [ ] Zero `#pragma warning disable`, `#nullable disable`, `!` null-forgiving suppressions or `NoWarn`.
- [ ] Project structure keeps `.cs` files in subdirectories rather than flat alongside `.csproj` (except `Program.cs`, and transitional `DTO`/`UnitTests` files until `0VP-T2-32` merges), and namespaces follow folders.
- [ ] Diff touches zero forbidden paths (`SOUL.md`, `skills/`, `.github/`, `.agents/`, `.claude/`, `WORKLOG.md`, `todos.json`, `bin/`, `obj/`, `.vs/`, `.env`), unless the linked issue explicitly targets those paths.
- [ ] Refactoring triggers follow the *Transitional windows* table in `SOUL.md` §5: before the owning issue merges, a PR that only touches the file gets a `SUGGESTION`, not a `BLOCKING` finding.
- [ ] On round 2, verify every `BLOCKING` finding from Round 1 is resolved and no regression was introduced.

## Owner Assignment Rules
- Findings in `src/`, `README.md` or `src/UAI.ZeroVP.API/UAI.ZeroVP.API.http` → `Owner: csharp-developer`
- Findings in `tests/` → `Owner: test-engineer`

## Output (return exactly this format)

```markdown
### Semantic Review – Round {{review_round}}/2

#### Acceptance Criteria Traceability
| Criterion # | Requirement summary | Production code (`file:line`) | Verifying test (`Class.Method`) | Status |
| ----- | ----- | ----- | ----- | ----- |
| 1 | ... | `src/...:42` | `...Tests.Method_Scenario_ExpectedResult` | MET |

#### Findings
| # | Severity | Owner | File:line | Finding & required fix |
| ----- | ----- | ----- | ----- | ----- |
| 1 | BLOCKING | csharp-developer | `src/...:18` | ... |

*(Write `none` in place of the Findings table if there are 0 blocking and 0 suggestion findings.)*

Blocking count: <n>
Suggestion count: <m>
Verdict: APPROVED | CHANGES_REQUESTED
```
