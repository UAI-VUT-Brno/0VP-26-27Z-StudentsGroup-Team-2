# Prompt: SOUL.md Pull Request review

Used by: `csharp-pr-reviewer` (`/csharp-reviewer` Stage 3).
The orchestrator replaces every `{{...}}` placeholder before sending.

---

Perform a read-only review of Pull Request **#{{pr_number}} – {{pr_title}}** (`{{head_ref}}` → `{{base_ref}}`, head `{{head_sha}}`).
Do not create, edit or delete any file.

## Pull Request

```json
{{pr_json}}
```

## Unified Diff (`gh pr diff {{pr_number}}`)

```diff
{{pr_diff}}
```

## Linked Issue (acceptance criteria source)

```json
{{linked_issue_json}}
```

(`none` when the PR body has no `Closes #<id>`; `unavailable (#<id>)` when it could not be fetched.)

## UTF-8 BOM Byte Check (added / modified `.cs` blobs at head)

```text
{{bom_check}}
```

(`OK <path>` = starts with `EF BB BF`; `MISSING_BOM <path>` = does not; `unavailable` when the head could not be fetched.)

## Constitution

{{soul_md}}

---

## Audit Dimensions

Read changed files in full with `git show {{head_sha}}:<path>` and compare with `git show origin/{{base_ref}}:<path>`
whenever the diff context is not enough. Cite every finding as `File:line` in the head version.

### Dimension 1 – Architectural Layering

- [ ] `ProjectReference`s stay one-way: `DTO <- Data <- API <- UnitTests` (`DTO` references nothing, `Data` never references `API`).
- [ ] No flat `.cs` files beside `.csproj` in new/refactored layout (except `Program.cs`, and transitional `DTO`/`UnitTests` files until `0VP-T2-32` merges); namespaces follow folders.
- [ ] No new `.csproj` project or NuGet package unless the linked issue explicitly requests it.
- [ ] No `using UAI.ZeroVP.Data.InMemory` in controllers or `TodoMcpTools`; data access only through `ITodoRepository`.
- [ ] `InMemoryTodoRepository` stays registered as a singleton (`AddInMemoryTodoData`); production constructors validate required dependencies via `ArgumentNullException.ThrowIfNull(...)` with zero `NullLogger<T>.Instance` fallback or sync I/O.
- [ ] Controllers and MCP tools return DTOs mapped via `TodoMapper`, never `TodoItem`.

### Dimension 2 – C# & .NET 10 Code Quality

- [ ] Every new or changed `TodoItem` property walks all six steps of `SOUL.md` §3.1: XML doc on non-sealed immutable `record TodoItem` without `IComparable<TodoItem>` (`{ get; init; }` on all properties, no `ICloneable` or `Clone()`), `TodoItemDto`,
      request DTOs with DataAnnotations (including optional `DueAtUtc` on `Create`/`Update`) and required `UserId`, all four `TodoMapper` methods (`ToDto`, `ToEntity`, `ToEntities`, `ApplyTo` — with `ApplyTo` and `SetCompletionState` using `with` expressions),
      Fail-Fast `List<TodoItem>` JSON persistence (`JsonException` on corrupted/invalid files without overwriting; no `List<TodoItem?>` or legacy `"team"` `userId` backfill), seed kept at exactly **18** items, all with an owner.
- [ ] Zero `DateTimeOffset.UtcNow`, `DateTime.UtcNow` or `DateTime.Now` in `src/`; time comes from `TimeProvider` or `nowUtc`.
- [ ] Validation uses DataAnnotations on DTOs (no manual `if` checks in actions); errors are RFC 9457 `ProblemDetails` /
      `ValidationProblemDetails`; `[ProducesResponseType]` for every status code (including `500 ProblemDetails` on touched controllers); `{id:guid}`; `CancellationToken` passed through; no `!await` in `if` or inline ternary `return await ... ? ... : ...`; no `Assembly.GetExecutingAssembly()` or `Process.GetCurrentProcess()` in controllers; API version read once (`Api:Version`, shared with OpenAPI) and no process id returned *(transitional `ProcessId` allowed until `0VP-T2-35` merges)*.
- [ ] Every public type and member has English `/// <summary>` (plus `<param>`, `<response code>`, `<example>` like neighbours); no `CS1591`.
- [ ] MCP tools keep `[McpServerTool(Name = "...", ReadOnly = true)]`, `[Description]` on method and every parameter, throw `McpException` with the id; `Program.cs` (if touched) gates `/mcp` behind `Mcp:Enabled`.
- [ ] `ITodoRepository` / `InMemoryTodoRepository` (if touched) use `ValueTask`/`ValueTask<T>` with direct `async`/`await` (no generic `MutateAsync<T>`/`ReadAsync<T>` wrappers or manual `new ValueTask<T>(...)`), carry complete `<exception>` XML docs, expose `GetAllAsync` / `GetByStatusAsync(TodoStatus)` / `GetByUserIdAsync(string userId, TodoStatus? status = null)` with `TodoStatus { Open, Closed }` (no `All` enum member, no `TodoQueryFilter`), validate `Guid.Empty` and duplicate JSON IDs, sort explicitly via `OrderByDescending`/`ThenBy`, use every accepted `CancellationToken`, document the `null` result of `GetByIdAsync`, use `StringComparer.Ordinal`, implement `IDisposable`, store immutable `TodoItem` records without cloning, validate storage writability at startup (`InitializeAsync`) without `Task.Delay` over `UnauthorizedAccessException`, enforce Fail-Fast `JsonException` without overwriting corrupted `todos.json`, persist write-through with inter-process locking when `StorageFilePath` is set, keep every `_items` access under the storage lock, disk first then memory, `AddRangeAsync` checks all IDs before writing (no `ConcurrentDictionary`, no full-store copies); `TodoStorageHostedService` uses 2-method `IHostedService`.
- [ ] Added and modified `.cs` files have a UTF-8 BOM: every `MISSING_BOM` line of the byte check is a finding at `<path>:1`
      (trust the byte check, not the diff text; if it is `unavailable`, say so in the Summary); no `#pragma warning disable`,
      `#nullable disable`, `!` null-forgiving operator or `NoWarn`; no whitespace errors.

### Dimension 3 – Tests

- [ ] Every acceptance criterion and checkbox of the linked issue maps to production code and at least one verifying test.
- [ ] Controller and MCP unit tests use `new Mock<ITodoRepository>(MockBehavior.Strict)` with every optional argument explicit in `Setup` / `Verify`.
- [ ] New or changed DataAnnotations are exercised via `Validator.TryValidateObject(..., validateAllProperties: true)` or HTTP integration tests.
- [ ] Happy path, 400, 404 and issue edge cases are asserted meaningfully (no tautologies); names follow `Method_Scenario_ExpectedResult`.
- [ ] Zero existing tests or assertions deleted, skipped (`Skip =`) or weakened unless the linked issue explicitly supersedes that prior contract (in which case affected tests are updated to assert the new specification).

### Dimension 4 – Review Boundaries & Documentation

- [ ] The diff touches no protected path (`SOUL.md`, `skills/`, `.github/`, `.agents/`, `.claude/`, `WORKLOG.md`, `todos.json`, `bin/`, `obj/`, `.vs/`, `.env`)
      unless the linked issue is explicitly about that path.
- [ ] If a REST or MCP contract changed, the Czech `README.md` and `src/UAI.ZeroVP.API/UAI.ZeroVP.API.http` match routes, parameters and status codes.
- [ ] Severity follows `SOUL.md` §5: `BLOCKING` only for its listed triggers and unmet criteria, everything else `SUGGESTION`; refactoring triggers follow its *Transitional windows* table.

## Output (return exactly this format)

```markdown
## C# Review – PR #{{pr_number}}

### Summary
<2–4 sentences: what the PR changes, linked issue, overall assessment.>

### Layering Check
| Rule | Status | Evidence |
| ----- | ----- | ----- |
| One-way `DTO <- Data <- API <- UnitTests` references | PASS / FAIL / N/A | `File:line` or `no .csproj changes` |
| No `UAI.ZeroVP.Data.InMemory` in controllers / MCP tools | PASS / FAIL / N/A | ... |
| Singleton repository lifecycle | PASS / FAIL / N/A | ... |
| No new projects / NuGet packages without issue request | PASS / FAIL / N/A | ... |

### Acceptance Criteria
| # | Criterion | Implementation (`File:line`) | Test (`Class.Method`) | Status |
| ----- | ----- | ----- | ----- | ----- |
| 1 | ... | `src/...:42` | `...Tests.Method_Scenario_ExpectedResult` | MET / PARTIAL / MISSING |

*(Write `No linked issue.` instead of the table when the linked issue is `none` or `unavailable`.)*

### Code Quality & Test Findings
| # | Severity | File:line | Finding | Required fix |
| ----- | ----- | ----- | ----- | ----- |
| 1 | BLOCKING | `src/...:18` | ... | ... |

*(Write `none` instead of the table if there are no findings.)*

### Verdict
Blocking count: <n>
Suggestion count: <m>
Verdict: APPROVED | CHANGES_REQUESTED
```
