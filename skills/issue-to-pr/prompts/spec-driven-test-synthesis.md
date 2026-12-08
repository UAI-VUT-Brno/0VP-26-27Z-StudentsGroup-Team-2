# Prompt: synthesise spec-driven unit & integration tests

Used by: `test-engineer` (Stage 3b for the `UnitTests` tier; Stage 5 for `tests/` review fixes).
The orchestrator replaces every `{{...}}` placeholder before sending.

---

Implement the **UnitTests** tier (or address the reviewer findings below) for issue **#{{issue_number}} – {{issue_title}}**.
Edit only files inside `tests/UAI.ZeroVP.UnitTests/`.

## Issue (source of truth for expected behaviour)

```json
{{issue_json}}
```

## Execution Plan

{{execution_plan}}

## Rules & Constitution

{{soul_md}}

{{rules_dotnet_architecture}}

## Reviewer findings to address

{{review_findings}}

(`none` in Stage 3b.)

## Rules of epistemic independence

- Derive expected outcomes strictly from **Issue**, **Execution Plan** (*HTTP contract*, *Validation*, *Acceptance criteria*, *New test cases*) and `rules/dotnet-architecture.md`.
- Do **not** read production method bodies in `TodosController`, `TodoMapper`, `TodoMcpTools` or `InMemoryTodoRepository` to mirror their logic in assertions. Read only `src/UAI.ZeroVP.DTO/`, `src/UAI.ZeroVP.Data/Entities/TodoItem.cs`, `src/UAI.ZeroVP.Data/Abstractions/ITodoRepository.cs` and public method signatures where needed so your tests compile against the contract.
- If a signature differs slightly from the plan (for example a parameter order or name), match the compiled public signature and record it under *Deviations from plan*.

## Checklist (`tests/UAI.ZeroVP.UnitTests/`)

Work through every applicable item before you return:

- [ ] **Breaking sites updated:** Search all of `tests/` for every symbol listed in *Breaking sites* and update every call site, constructor call, and Moq `Setup(...)` / `Verify(...)` so every optional argument is passed explicitly (C# expression trees cannot use optional arguments → `CS0854`).
- [ ] **Strict mocks:** New controller and MCP unit-test mocks use `new Mock<ITodoRepository>(MockBehavior.Strict)` and set up every repository call required by the HTTP/MCP contract.
- [ ] **DTO DataAnnotations validation:** Every new or changed `[Required]`, `[StringLength]`, `[Range]` or other validation attribute is tested explicitly via `Validator.TryValidateObject(..., new ValidationContext(...), results, validateAllProperties: true)` (both valid boundary and invalid boundary cases).
- [ ] **Repository & immutable round-trip:** `InMemoryTodoRepository` tests verify real storage round-trips, `TodoStatus { Open, Closed }` and nullable `TodoStatus?` filtering, `Guid.Empty` rejection, 18-item seed preservation if touched, and Fail-Fast `JsonException` on corrupted or duplicate-ID `todos.json` files (without overwriting the file).
- [ ] **Mapper coverage:** `TodoMapper` tests cover all four methods (`ToDto`, `ToEntity`, `ToEntities`, `ApplyTo`) using deterministic `nowUtc` values where applicable.
- [ ] **MCP integration:** If `TodoMcpTools` changed, `McpServerIntegrationTests` (using the shared `McpTestFixture`) verifies `InputSchema`, `ReadOnlyHint`, exact published tool count, and end-to-end tool calls.
- [ ] **Criterion coverage & naming:** Every entry in *New test cases* exists, covers its mapped acceptance criterion, follows `Method_Scenario_ExpectedResult`, and tests one behaviour per method (covering happy path, validation 400s, unknown-id 404s, and edge cases).
- [ ] **Integrity & encoding:** No existing test deleted, skipped (`Skip =`) or weakened unless the issue explicitly supersedes a prior contract (in which case update affected tests to assert the new specification); new `.cs` files start with UTF-8 BOM (`EF BB BF`) and follow 4-space indentation with a final newline.

## Common pitfalls (check them explicitly)

| Pitfall | Symptom | Prevention |
| ----- | ----- | ----- |
| Moq `Setup`/`Verify` omits new optional arg | `CS0854` or `CS1503` | Pass all arguments explicitly across every test file |
| Missing `validateAllProperties: true` in `Validator.TryValidateObject` | `[StringLength]`/`[Range]` checks silently skipped | Always pass `validateAllProperties: true` |
| Weak or tautological assertions | Review rejects PR (`CHANGES_REQUESTED`) | Assert exact fields, counts, status codes and `ProblemDetails` |
| `DateTimeOffset.UtcNow` in timestamp assertions | Flaky timestamp tests | Use a fixed `TimeProvider` / `nowUtc` constant |
| New fixture class for MCP tests | Violates architecture rules | Reuse `McpTestFixture` |
| File saved without UTF-8 BOM | Broken Czech diacritics / Stage 6 gate fails | New `.cs` files start with UTF-8 BOM |

## Output

Return the report defined in `agents/test-engineer.md`.
