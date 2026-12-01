# Evaluation Report: `/issue-to-pr` Multi-Agent Workflow & Automated `/csharp-reviewer`

- **Repository:** `UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2` (`UAI.ZeroVP` – .NET 10 ToDo REST API & Read-Only MCP Server)
- **Task:** Issue [#67](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/issues/67) (`0VP-T2-30`)
- **Author:** `@luxat26`
- **Date:** 2026-12-01
- **Related Artifacts:**
  - Agent Constitution: [`SOUL.md`](../SOUL.md)
  - Autonomous Workflow Skill: [`skills/issue-to-pr/SKILL.md`](../skills/issue-to-pr/SKILL.md)
  - Automated PR Reviewer Skill: [`skills/csharp-reviewer/SKILL.md`](../skills/csharp-reviewer/SKILL.md)
  - Verification Script (Windows): [`skills/issue-to-pr/scripts/verify-and-test.ps1`](../skills/issue-to-pr/scripts/verify-and-test.ps1)
  - Comparative Benchmark Report: [`docs/benchmark-report.md`](benchmark-report.md)
  - MCP Server Guide: [`docs/mcp.md`](mcp.md)
  - Execution Transcripts: [`e2e-issue-to-pr-run-58.md`](benchmark/transcripts/e2e-issue-to-pr-run-58.md), [`e2e-issue-to-pr-run-61.md`](benchmark/transcripts/e2e-issue-to-pr-run-61.md), [`e2e-issue-to-pr-run-71.md`](benchmark/transcripts/e2e-issue-to-pr-run-71.md), [`e2e-issue-to-pr-run-73.md`](benchmark/transcripts/e2e-issue-to-pr-run-73.md), [`fr5-self-healing-verification.md`](benchmark/transcripts/fr5-self-healing-verification.md)

---

## Executive Summary

Across Phases 3 and 4 of `UAI.ZeroVP`, Team 2 evolved `/issue-to-pr` from a linear 5-stage pipeline into a **6-stage epistemically isolated state machine** grounded in a shared repository constitution ([`SOUL.md`](../SOUL.md)), paired with a standalone read-only Pull Request reviewer ([`/csharp-reviewer`](../skills/csharp-reviewer/SKILL.md)).

End-to-end evaluation across two historical v1 baseline runs ([#58 → PR #59](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/pull/59), [#61 → PR #62](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/pull/62)) and two new v2 + `/csharp-reviewer` demo runs ([#71 → PR #72](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/pull/72), [#73 → PR #74](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/pull/74)) demonstrates:

- **100% unattended completion:** All four end-to-end runs reached a CI-green Pull Request with **`0/4` Stage 4 self-healing repairs** and **`1/2` Stage 5 semantic review rounds** (`APPROVED`).
- **Epistemic isolation works in practice:** Splitting `csharp-developer` (`src/`, `README.md`, `.http`) from `test-engineer` (`tests/UAI.ZeroVP.UnitTests/`) prevented test assertions from mirroring production method bodies, while `test-engineer` independently caught an unpredicted `GetAllAsync` breaking call site in `TodoUserTasksTests.cs:181,185` during Demo Run #71.
- **Automated `SOUL.md` PR reviews on GitHub:** `/csharp-reviewer` audited both new demo PRs against `SOUL.md`, verified UTF-8 BOMs at raw Git blob level, mapped every acceptance criterion to `File:line` and `Class.Method`, and posted structured `APPROVED` comments directly on GitHub ([PR #72 comment](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/pull/72#issuecomment-7306787269), [PR #74 comment](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/pull/74#issuecomment-7307061021)).
- **Deterministic Windows hygiene remains essential:** In Demo Run #71, `verify-and-test.ps1` automatically fixed **6/17 missing UTF-8 BOMs** and `git diff --check` caught **4 trailing EOF blank lines** in `DTO` files before any commit was pushed.

---

## 1. Workflow & `SOUL.md` Architecture

### 1.1 `SOUL.md` – Shared Agent Constitution

[`SOUL.md`](../SOUL.md) (127 lines) serves as the single authoritative contract consumed by both `/issue-to-pr` and `/csharp-reviewer`, organized into 5 canonical sections:

1. **Agent Identity & Roles:** Defines `.NET 10` engineering assistants under human oversight (`@Castulik`, `@pmikes1`, `@stepanch284`, `@luxat26`), precedence (`Explicit GitHub issue > SOUL.md & rules/* > surrounding conventions`), real-file inspection before acting, and `BLOCKING:` halts on underspecified core specs.
2. **Architectural Layering & Dependency Rules:** Enforces the strict one-way chain `UAI.ZeroVP.DTO <- UAI.ZeroVP.Data <- UAI.ZeroVP.API <- UAI.ZeroVP.UnitTests`, forbids `using UAI.ZeroVP.Data.InMemory` in controllers/MCP tools, and preserves singleton `InMemoryTodoRepository` registration.
3. **C# & .NET 10 Coding Conventions:** Codifies the 7-step `TodoItem` field propagation checklist (`TodoItem`, `Clone()`, `TodoItemDto`, request DTOs, all 4 `TodoMapper` methods, backward-compatible `todos.json`, 18-item `Seed()` invariant), deterministic `TimeProvider` / `nowUtc`, DataAnnotations + RFC 9457 `ProblemDetails`, zero-warning `CS1591` XML docs, read-only MCP (`ReadOnly = true`, `[Description]`), UTF-8 with BOM on `.cs` files, and zero diagnostic suppressions.
4. **Testing & Verification Standards:** Mandates spec-driven independence, `MockBehavior.Strict` with explicit Moq expression-tree arguments (`CS0854`), real `Validator.TryValidateObject(..., validateAllProperties: true)` coverage, shared `McpTestFixture`, `Method_Scenario_ExpectedResult` naming, and no deleted/skipped/weakened assertions.
5. **Review Boundaries & Severity Model:** Enforces `EnableWriteTools: false` for reviewers, human ownership of merges, protected governance paths (`SOUL.md`, `skills/`, `.github/`, `.agents/`, `WORKLOG.md`, `todos.json`, `bin/`, `obj/`, `.vs/`, `.env`), and calibrated `BLOCKING` vs. `SUGGESTION` verdicts (`APPROVED` iff `Blocking count == 0`).

### 1.2 Six-Stage `/issue-to-pr` State Machine

[`skills/issue-to-pr/SKILL.md`](../skills/issue-to-pr/SKILL.md) orchestrates one GitHub issue through 6 stages without human confirmation between stages:

```mermaid
flowchart LR
    S1["Stage 1: Pre-flight<br/>(clean tree, dotnet 10, gh, baseline)"] --> S2["Stage 2: Plan + Spec Gate<br/>(architect-planner, read-only)"]
    S2 -->|"Path + Coverage + Ambiguity OK"| S3a["Stage 3a: Production Tiers<br/>(DTO -> Data -> API, isolated .csproj builds)"]
    S3a -->|"0 errors, 0 warnings"| S3b["Stage 3b: Parallel Split<br/>(test-engineer || csharp-developer Docs)"]
    S3b -->|"BOM + diff check + tier commits"| S4["Stage 4: Self-Healing Loop<br/>(verify-and-test.ps1, max 4x qa-repair-agent)"]
    S4 -->|"All tests pass, 0 warnings"| S5["Stage 5: Semantic Review<br/>(code-reviewer, read-only, max 2 rounds)"]
    S5 -->|"CHANGES_REQUESTED (Round 1)"| FIX["Owner Fix<br/>(csharp-developer / test-engineer)"]
    FIX --> S4
    S5 -->|"APPROVED (0 BLOCKING)"| S6["Stage 6: Hygiene & Release<br/>(BOM, diff, NuGet, release-agent PR)"]
    S6 -->|"Optional hook"| REV["/csharp-reviewer<br/>(gh pr comment)"]

    S1 -->|"Gate fail"| AB["ABORT (No PR)"]
    S2 -->|"2nd invalid plan / BLOCKING:"| AB
    S4 -->|"Red after 4/4"| AB
    S5 -->|"CHANGES_REQUESTED after 2/2"| AB
    S6 -->|"Hygiene / NuGet fail"| AB
```

Key upgrades over the v1 5-stage pipeline:
- **Isolated per-tier `.csproj` builds (Stage 3a):** `DTO`, `Data`, and `API` are each built in isolation (`dotnet build src/UAI.ZeroVP.<Tier>/...csproj -c Release`) immediately after synthesis, catching `CS1591` or signature errors before higher layers are written.
- **Epistemic isolation (Stage 3b):** `test-engineer` writes tests from the GitHub issue, Execution Plan, and public signatures—never copying `src/` method bodies—while `csharp-developer` updates `README.md` and `UAI.ZeroVP.API.http` in parallel before review.
- **Arbitration in Stage 4:** `qa-repair-agent` compares code vs. independent test mismatches against the GitHub issue JSON and `SOUL.md` rather than blindly assuming one side is right.
- **Adversarial pre-PR review (Stage 5):** `code-reviewer` audits `git diff main...HEAD` across 4 passes (Acceptance Criteria Traceability, Silent `.NET 10` Invariants, Test Quality & Anti-Cheat, Documentation & Hygiene) and routes `BLOCKING` findings to their exact owner (`csharp-developer` or `test-engineer`).

### 1.3 Automated Pull Request Reviewer (`/csharp-reviewer`)

[`skills/csharp-reviewer/SKILL.md`](../skills/csharp-reviewer/SKILL.md) reviews any open Pull Request against `SOUL.md` in 4 stages:
1. **Pre-flight:** Verifies `gh auth status`, normalizes `#<PR>` / `<PR>` / PR URL, and loads `SOUL.md`.
2. **PR Ingestion & Byte-Level BOM Check:** Fetches PR metadata (`gh pr view`), unified diff (`gh pr diff`), linked issue (`Closes #<id>`), `pull/<PR>/head` + `<baseRefName>` Git objects, and inspects the raw leading bytes (`EF BB BF`) of every added/modified `.cs` blob at `headRefOid`.
3. **Read-Only Review (`csharp-pr-reviewer`):** Audits Architectural Layering, C# & .NET 10 Code Quality, Tests, and Review Boundaries & Documentation, returning a structured Markdown report with `File:line` evidence.
4. **Validation & Comment:** Validates report structure (`Blocking count == 0` iff `Verdict: APPROVED`), appends the attribution footer, and posts **one** `gh pr comment` (never `gh pr merge` or formal GitHub approval).

---

## 2. Prompts, Tool Boundaries & Verification Gates

### 2.1 Subagent Least-Privilege Matrix

| Workflow | Subagent | `EnableWriteTools` | Declared Scope / Allowed Operations | Prompt Template |
| ----- | ----- | ----- | ----- | ----- |
| `/issue-to-pr` | `architect-planner` | `false` | Read/search repo, `gh issue view`; no file writes or builds | [`decompose-issue.md`](../skills/issue-to-pr/prompts/decompose-issue.md) |
| `/issue-to-pr` | `csharp-developer` | `true` | Edit `src/`, `README.md`, `UAI.ZeroVP.API.http` only (never `tests/`, no shell) | [`csharp-layer-synthesis.md`](../skills/issue-to-pr/prompts/csharp-layer-synthesis.md) |
| `/issue-to-pr` | `test-engineer` | `true` | Edit `tests/UAI.ZeroVP.UnitTests/` only from spec & signatures (never `src/`, no shell) | [`spec-driven-test-synthesis.md`](../skills/issue-to-pr/prompts/spec-driven-test-synthesis.md) |
| `/issue-to-pr` | `qa-repair-agent` | `true` | `dotnet build` / `dotnet test` / `verify-and-test.ps1`, edit failing `src/` or `tests/` | [`compiler-test-reflection.md`](../skills/issue-to-pr/prompts/compiler-test-reflection.md) |
| `/issue-to-pr` | `code-reviewer` | `false` | Read/search repo, read-only `git diff`/`log`/`status`; no file writes or builds | [`semantic-code-review.md`](../skills/issue-to-pr/prompts/semantic-code-review.md) |
| `/issue-to-pr` | `release-agent` | `true` | Read-only `git`, `git push -u`, NuGet scan, `gh pr create` (never merges or edits code) | [`generate-pr.md`](../skills/issue-to-pr/prompts/generate-pr.md) |
| `/csharp-reviewer` | `csharp-pr-reviewer` | `false` | Read/search repo, `git show`/`diff`/`log`/`grep`/`ls-tree`; no writes or `gh` | [`review-pull-request.md`](../skills/csharp-reviewer/prompts/review-pull-request.md) |

Dual-runtime wiring keeps the same definitions usable in both **Antigravity** (`.agents/skills.json` → `define_subagent` / `invoke_subagent`) and **VS Code GitHub Copilot** (`.github/prompts/issue-to-pr.prompt.md` and `.github/prompts/csharp-reviewer.prompt.md`, which prepend explicit `You are read-only` guardrails for `architect-planner`, `code-reviewer`, and `csharp-pr-reviewer`).

### 2.2 Deterministic Verification Gates

1. **Pre-commit & Stage 4 (`verify-and-test.ps1`):**
   - Checks and auto-prepends UTF-8 BOM (`EF BB BF`) on changed `.cs` files (or fails under `-CheckOnly`).
   - Runs `git diff --check` across working tree, staged changes, and `main...HEAD`.
   - Executes `dotnet test UAI.ZeroVP.sln --configuration Release`, deduplicating compiler diagnostics (`CSxxxx`) and parsing both English and Czech .NET SDK test summaries.
2. **Stage 6 Release Gates:**
   - Re-verifies `verify-and-test.ps1 -CheckOnly -SkipTests`.
   - Runs `dotnet list UAI.ZeroVP.sln package --vulnerable --include-transitive` (matching English and Czech SDK outputs).
   - Verifies committed scope (`git diff --name-only main...HEAD`) excludes `bin/`, `obj/`, `.vs/`, `todos.json`, `.env`, `SOUL.md`, `skills/`, `.github/`, `.agents/`, and `WORKLOG.md`.

---

## 3. Demo Issues & Pull Requests Summary

| Run & Issue | Workflow Version | Resulting PR & CI | `/csharp-reviewer` Comment | Tests (Base → Final) | Stage 4 Repairs | Stage 5 Review | Wall-Clock Time |
| ----- | ----- | ----- | ----- | ----- | ----- | ----- | ----- |
| [#58](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/issues/58) (`0VP-T2-25-E2E` Category tag) | v1 (5-stage) | [PR #59](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/pull/59) (closed, CI `43s` PASS) | N/A (pre-`SOUL.md`) | `174 → 206` (`+32`) | `0/4` | N/A | E2E unattended |
| [#61](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/issues/61) (`0VP-T2-26-BENCH` Project tag) | v1 (5-stage) | [PR #62](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/pull/62) (closed, CI `53s` PASS) | N/A (pre-`SOUL.md`) | `174 → 212` (`+38`) | `0/4` | N/A | `20 min 09 s` to PR |
| [#71](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/issues/71) (`0VP-T2-30-DEMO-1` EstimatedMinutes) | v2 (6-stage + `SOUL.md`) | [PR #72](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/pull/72) (closed, [CI PASS](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/actions/runs/46616666558/job/142535440515)) | [Comment (`APPROVED`, `0B/0S`)](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/pull/72#issuecomment-7306787269) | `174 → 201` (`+27`) | `0/4` | `1/2` (`APPROVED`, `0B/1S`) | `13 min 04 s` to PR (`15 min 02 s` w/ review) |
| [#73](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/issues/73) (`0VP-T2-30-DEMO-2` `GET /api/todos/overdue`) | v2 (6-stage + `SOUL.md`) | [PR #74](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/pull/74) (closed, [CI PASS](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/actions/runs/46618648546/job/142542254602)) | [Comment (`APPROVED`, `0B/0S`)](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/pull/74#issuecomment-7307061021) | `174 → 185` (`+11`) | `0/4` | `1/2` (`APPROVED`, `0B/0S`) | `8 min 31 s` to PR (`10 min 26 s` w/ review) |

*(Note: All temporary demo PRs were closed without merging after CI and `/csharp-reviewer` completed so `main` stays clean while preserving permanent GitHub PR, CI, and review comment URLs.)*

---

## 4. Critical Evaluation (Worked / Failed / Manual Fixes)

### 4.1 What Worked End-to-End Without Intervention

1. **Real-file grounding prevented spec-drift bugs:** In Demo Run #73, the issue text referred to `DueDate`, whereas `TodoItem` uses `DueAtUtc`. Following `SOUL.md` §1 (*Open real files first*), `architect-planner` inspected `TodoItem.cs` and mapped the plan to `DueAtUtc`, avoiding a compilation failure or hallucinated property.
2. **Isolated per-tier `.csproj` builds (Stage 3a):** Building `DTO`, `Data`, and `API` individually caught any `CS1591` XML doc or reference issues immediately at the originating tier (`0` errors, `0` warnings across all 5 isolated builds in #71 and #73).
3. **Epistemic isolation + parallel Stage 3b:** Running `test-engineer` and `csharp-developer` (`Docs`) in parallel cut synthesis wall-clock time (`13 min 04 s` for #71 vs. `20 min 09 s` for the comparable #61 run) while keeping tests spec-driven (`Validator.TryValidateObject` boundary tests `0`/`1`/`1440`/`1441`, `FixedTimeProvider`, `MockBehavior.Strict`).
4. **Zero-repair convergence (`0/4`):** Both new demo runs passed `verify-and-test.ps1` on the first Stage 4 execution (`201/201` and `185/185`).
5. **Dual-layer review (`code-reviewer` + `/csharp-reviewer`):** Stage 5 `code-reviewer` caught a minor `SUGGESTION` on `TodoMcpTools.ListTodos` method `[Description]` in #71, and `/csharp-reviewer` independently verified raw `.cs` UTF-8 BOMs, layering, and `File:line` traceability on GitHub.

### 4.2 What Failed, Hit Limitations, or Needed Hardening

| Area | Observed Issue / Limitation | Resolution / Hardening Applied |
| ----- | ----- | ----- |
| **Windows UTF-8 BOM** | IDE file-edit tools frequently strip or omit `EF BB BF` on `.cs` files (`6/17` files missing BOM in #71, `7/17` in #61, `8` in #58). | Automated in `verify-and-test.ps1` before Stage 3 commits and verified at raw blob level by `/csharp-reviewer`. |
| **Trailing EOF blank lines** | In #71, `csharp-developer` left an extra blank line at EOF on all 4 modified `DTO` `.cs` files, failing `git diff --check`. | Caught deterministically by `verify-and-test.ps1 -SkipTests`; trimmed trailing newlines before committing. |
| **Incomplete planner breaking-site search** | In #71, `architect-planner` listed 10 breaking sites for `GetAllAsync` but missed `TodoUserTasksTests.cs:181,185`. | `test-engineer` searched `tests/` independently and fixed `TodoUserTasksTests.cs` before Stage 4, preventing a `CS1503` build failure. |
| **Moq `CS0854` with optional params** | Adding optional parameters to `ITodoRepository` breaks all `Setup`/`Verify` expression trees that omit them. | Documented in `SOUL.md` §4 & `dotnet-architecture.md` §8; verified via `fr5-self-healing-verification.md` (`1/4` repair). |
| **Czech .NET SDK locale** | Localized `dotnet test` output (`Úspěšné`/`Neúspěšné`/`Počet chyb`) breaks English-only regex parsers. | `verify-and-test.ps1` uses Unicode-escaped patterns supporting both EN and CS locales. |
| **`{{soul_md}}` placeholder drift (resolved)** | Initial v2 prompt templates omitted `{{soul_md}}` in `decompose-issue.md`, `csharp-layer-synthesis.md`, and `spec-driven-test-synthesis.md` for Mode 1 runs. | Resolved before merge in PR #68 (`e1ed2ba` / `4e146a8`); all 5 subagent prompt templates now receive `SOUL.md` consistently. |
| **Older `gh.exe` CLI quirks on Windows** | `gh.exe` installed in `%LOCALAPPDATA%\Programs\gh` (not in default `PATH`); `gh issue view <N>` without `--json` fails on GitHub's deprecated `projectCards` GraphQL field. | Invoked via explicit path / `PATH` prepend and always passed `--json number,title,body,labels,state` (or `gh api`). |

### 4.3 Recommendations for Future Iterations

- **Normalize EOF newlines in `verify-and-test.ps1`:** Optionally warn or trim extra trailing blank lines on `.cs` files alongside BOM enforcement so `git diff --check` never trips on editor trailing newlines.
- **Add a negative-path `/csharp-reviewer` demo run:** Deliberately introduce a `SOUL.md` violation (such as a missing `Clone()` field or `DateTimeOffset.UtcNow` in `src/`) in a temporary PR to verify `/csharp-reviewer`'s `CHANGES_REQUESTED` verdict and `File:line` precision end-to-end.
- **Document `gh issue view --json` requirement:** Always pass `--json` when running `gh issue view` against older GitHub CLI binaries to avoid the deprecated `projectCards` GraphQL error.
