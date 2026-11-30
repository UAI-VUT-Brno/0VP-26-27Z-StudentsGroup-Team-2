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
- [ ] New `TodoItem` properties have XML docs and are copied in `TodoItem.Clone()`.
- [ ] All four `TodoMapper` methods (`ToDto`, `ToEntity`, `ToEntities`, `ApplyTo`) handle new fields explicitly and consistently.
- [ ] Time flows via `TimeProvider` / `nowUtc` — zero `DateTimeOffset.UtcNow` or `DateTime.Now` in `src/`.
- [ ] Input validation uses DataAnnotations on DTOs (not manual `if` checks inside controller actions); internal fields (`UpdatedAtUtc`) stay out of `TodoItemDto`.
- [ ] REST actions use `{id:guid}`, pass `CancellationToken`, declare `[ProducesResponseType]` for every status code, return `CreatedAtRoute` (201) / `NotFoundTodo(id)` (404) / RFC 9457 `ProblemDetails`, and never reference `UAI.ZeroVP.Data.InMemory`.
- [ ] MCP tools (if touched) stay `[McpServerTool(..., ReadOnly = true)]` with `[Description]` on method and every parameter, return DTOs, and throw `McpException` containing the id on missing items.
- [ ] `InMemoryTodoRepository` clones in and out, preserves the `TryGetValue` + `TryUpdate` loop and all-or-nothing batch semantics, keeps exactly **18** seeded items, and remains backward-compatible with older `todos.json` files.
- [ ] Public members carry complete English XML documentation (`/// <summary>`, `<param>`, `<response code>`, `<example>` where neighbouring properties have it); existing Czech comments were not overwritten.

### Pass 3 – Test Quality & Anti-Cheat
- [ ] DTO DataAnnotations (`[Required]`, `[StringLength]`, `[Range]`, etc.) are actively tested via `Validator.TryValidateObject(..., validateAllProperties: true)` or integration HTTP calls.
- [ ] Controller and MCP unit tests use `new Mock<ITodoRepository>(MockBehavior.Strict)` with explicit arguments in `Setup`/`Verify`.
- [ ] Happy path, validation errors (400), missing resources (404), `Clone()` round-trip, and issue edge cases are all asserted meaningfully (no tautological assertions like `true.Should().BeTrue()`).
- [ ] Zero existing tests or assertions were deleted, skipped (`Skip =`) or weakened without explicit justification in the issue.

### Pass 4 – Documentation & Hygiene
- [ ] If a public REST or MCP contract changed, Czech `README.md` (*Endpointy* / *MCP Server*) and `src/UAI.ZeroVP.API/UAI.ZeroVP.API.http` accurately match the actual routes, query/body parameter names, constraints and status codes.
- [ ] Zero `#pragma warning disable`, `#nullable disable`, `!` null-forgiving suppressions or `NoWarn`.
- [ ] Diff touches zero forbidden paths (`SOUL.md`, `skills/`, `.github/`, `.agents/`, `WORKLOG.md`, `todos.json`, `bin/`, `obj/`, `.vs/`, `.env`).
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
