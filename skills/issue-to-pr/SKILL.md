---
name: issue-to-pr
description: "Turns a GitHub issue of the UAI.ZeroVP repository into a tested, review-ready Pull Request without human interaction. Use when the user runs `/issue-to-pr #42`, `/issue-to-pr 42` or `/issue-to-pr <GitHub issue URL>`, or asks to implement an issue end to end (branch, C# code, tests, docs, PR)."
---

# /issue-to-pr – autonomous issue → Pull Request workflow

This skill drives one GitHub issue through a fixed **6-stage state machine** with epistemic isolation between code and tests and an adversarial semantic review loop:

```text
[1 Pre-flight] -> [2 Plan + Spec Gate] -> [3a Code Tiers] -> [3b Tests || Docs] -> [4 Self-healing Test Loop]
      |                    |                                                              |            |
      |                    |                                                              v        FAIL (4/4)
      |                    |                     +--- CHANGES_REQUESTED (max 2x) --- [5 Semantic Review] |
      |                    |                     |                                        |              |
      |                    |                     v                                    APPROVED        Round 2
      |                    |             [Fix -> Stage 4]                                 |           CHANGES
      |                    |                                                              v              |
      |                    |                                                   [6 Hygiene & PR Release]  |
      |                    |                                                              |              |
      +--------------------+------------------ any FAIL / gate / ABORT -------------------+--------------+--> [ABORT: report, no PR]
```

You are the **orchestrator**. You do not write C#, tests or documentation yourself. You run the shell gates
and the commits, pass context between stages and delegate work to six specialised subagents.
The run is **unattended**: never ask the user for confirmation between stages.
The only way to stop early is the ABORT state described below.

## Files this skill uses

Links in this table are relative to this skill folder (`skills/issue-to-pr/`).
All other paths in this file and all shell commands are relative to the repository root.

| Purpose | File |
| ----- | ----- |
| Agent constitution (always load) | [`../../SOUL.md`](../../SOUL.md) |
| Architectural rules (always load) | [`rules/dotnet-architecture.md`](rules/dotnet-architecture.md) |
| Git & hygiene rules (always load) | [`rules/git-workflow.md`](rules/git-workflow.md) |
| Planner subagent | [`agents/architect-planner.md`](agents/architect-planner.md) + [`prompts/decompose-issue.md`](prompts/decompose-issue.md) |
| Developer subagent (code & docs) | [`agents/csharp-developer.md`](agents/csharp-developer.md) + [`prompts/csharp-layer-synthesis.md`](prompts/csharp-layer-synthesis.md) |
| Independent test subagent | [`agents/test-engineer.md`](agents/test-engineer.md) + [`prompts/spec-driven-test-synthesis.md`](prompts/spec-driven-test-synthesis.md) |
| Repair subagent | [`agents/qa-repair-agent.md`](agents/qa-repair-agent.md) + [`prompts/compiler-test-reflection.md`](prompts/compiler-test-reflection.md) |
| Semantic reviewer subagent | [`agents/code-reviewer.md`](agents/code-reviewer.md) + [`prompts/semantic-code-review.md`](prompts/semantic-code-review.md) |
| Release subagent | [`agents/release-agent.md`](agents/release-agent.md) + [`prompts/generate-pr.md`](prompts/generate-pr.md) |
| Verification helper (Windows) | [`scripts/verify-and-test.ps1`](scripts/verify-and-test.ps1) |

Read `SOUL.md` and both rule files before Stage 1 and pass them to every subagent you invoke.
If any file from the table is missing, ABORT with reason `skill incomplete: <path>`.

## Input

Accept exactly one issue reference and normalise it to a number `<N>`:

| Input form | Example | Parsed `<N>` |
| ----- | ----- | ----- |
| Hash + number | `/issue-to-pr #42` | `42` |
| Bare number | `/issue-to-pr 42` | `42` |
| Issue URL | `/issue-to-pr https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/issues/42` | `42` |

Rules:

- Use the regex `^#?(\d+)$` for the first two forms and `/issues/(\d+)` for the URL form.
- A URL that points to a different repository than `git remote get-url origin` → ABORT (`issue belongs to another repository`).
- A pull request URL (`/pull/<N>`) or no number at all → ABORT (`invalid issue reference`).

## Subagent execution

Each subagent file in `agents/` starts with YAML frontmatter (`name`, `description`, `tools`, `EnableWriteTools`).
That frontmatter is the **single source of truth** for the subagent's tool scope. Never widen it.

| Subagent | Stage | `EnableWriteTools` | Allowed to |
| ----- | ----- | ----- | ----- |
| `architect-planner` | 2 | `false` | read files, search the codebase, run `gh issue view` |
| `csharp-developer` | 3a, 3b, 5 | `true` | edit `src/`, `README.md`, `src/UAI.ZeroVP.API/UAI.ZeroVP.API.http` (never `tests/`) |
| `test-engineer` | 3b, 5 | `true` | edit `tests/UAI.ZeroVP.UnitTests/` from issue & plan (never `src/`) |
| `qa-repair-agent` | 4, 6 | `true` | run `dotnet build` / `dotnet test`, arbitrate & edit files named in diagnostics |
| `code-reviewer` | 5 | `false` | read files, search codebase, run read-only `git diff` / `git log` / `git status` |
| `release-agent` | 6 | `true` | run Git, `dotnet list package`, `gh pr create` |

Pick the first mode the current runtime supports:

1. **Antigravity (native subagents).** At the start of the run, register every subagent once with
   `define_subagent`: the name and `EnableWriteTools` value come from the agent file's frontmatter,
   and the agent file body is the subagent's system instructions. Then run each stage with
   `invoke_subagent`, passing the filled-in prompt template from `prompts/` as the task.
2. **VS Code GitHub Copilot (agent mode) or Claude Code (`Task` tool).** Use the subagent tool: `agent/runSubagent` (shown as
   *Run Subagent*) in Copilot, `Task` in Claude Code. A subagent does not see this conversation, so its prompt must contain, in this order:
   the full agent file, `SOUL.md` and both rule files, the filled-in prompt template and the stage input.
   Neither Copilot nor Claude Code can enforce `EnableWriteTools: false` for such a subagent, so for **both**
   `architect-planner` and `code-reviewer` state the restriction explicitly at the top of the prompt:
   `You are read-only. Do not create, edit or delete any file.`
3. **No subagent support.** Run the stage yourself: load the agent file as your role for that stage,
   follow its tool scope literally, then drop the role before the next stage.

Every subagent call is stateless. Give it all the context it needs and keep its output for later stages.
Keep stage outputs in the conversation (or in the OS temp directory). Never write run artefacts into the repository.

## Stage 1 – Ingestion & pre-flight

Run these gates in order. Any failure → ABORT.

1. **Clean tree.** `git status --porcelain` must not list tracked changes (lines not starting with `??`).
   Untracked files are tolerated and must never be staged (see `rules/git-workflow.md`).
2. **Tools available.** `dotnet --version` reports 10.x and `gh auth status` succeeds.
3. **Fetch the issue.**

   ```bash
   gh issue view <N> --json number,title,body,labels
   ```

   ABORT if the command fails or the issue is closed (`gh issue view <N> --json state`).
4. **Derive the branch name** `feat/t2-<N>-<short-slug>` as defined in `rules/git-workflow.md`.
5. **Create the branch from fresh `main`.**

   ```bash
   git checkout main
   git pull --ff-only origin main
   git checkout -b feat/t2-<N>-<short-slug>
   ```

   ABORT if the branch already exists locally or on `origin` (`git ls-remote --heads origin <branch>`).
   Never reuse, reset or force-push an existing branch.
6. **Baseline.** Run `dotnet test UAI.ZeroVP.sln --configuration Release` once and record the number of passed tests.
   ABORT if `main` itself is red: the workflow must not mix its own changes with an existing failure.

Output of Stage 1: issue JSON, branch name, baseline test count.

## Stage 2 – Planning & spec gate (read-only)

Invoke `architect-planner` with `prompts/decompose-issue.md`, the issue JSON, `SOUL.md` and both rule files.
It must not modify anything.

The returned **Execution Plan** must name, per tier, the exact files to create or change:
`DTO` → `Data` → `API` → `UnitTests` → `Docs`. A tier with no changes is listed as `none`.
It must also list breaking sites and *New test cases* with a `Criterion #` column covering every acceptance criterion.

Check these three gates in order:

1. **Path gate:** the plan exists, every file path is inside `src/`, `tests/`, `README.md` or
   `src/UAI.ZeroVP.API/UAI.ZeroVP.API.http`, and it does not touch `SOUL.md`, `skills/`, `.github/`, `.agents/`, `.claude/` or `WORKLOG.md`.
2. **Coverage gate:** every numbered item in *Acceptance criteria* maps to at least one entry in *New test cases* (`Criterion #`).
3. **Ambiguity gate:** if *Open questions* starts with or contains `BLOCKING:`, **ABORT** immediately with the blocking question
   instead of guessing (`RULE_PRECEDENCE:` conflicts resolved by `rules/dotnet-architecture.md` may proceed and are noted in the PR).

If the path or coverage gate fails, re-invoke `architect-planner` once with the exact violation listed. A second invalid plan → ABORT.

## Stage 3 – Split synthesis (code vs. tests isolation + docs)

### Stage 3a – Production code tiers (`csharp-developer`)

Invoke `csharp-developer` (with `SOUL.md`, `rules/dotnet-architecture.md` and `review_findings: none`) **once per non-`none` production tier, strictly in dependency order**,
building **only that project in isolation** after each tier:

1. `UAI.ZeroVP.DTO` → `dotnet build src/UAI.ZeroVP.DTO/UAI.ZeroVP.DTO.csproj --configuration Release`
2. `UAI.ZeroVP.Data` → `dotnet build src/UAI.ZeroVP.Data/UAI.ZeroVP.Data.csproj --configuration Release`
3. `UAI.ZeroVP.API` → `dotnet build src/UAI.ZeroVP.API/UAI.ZeroVP.API.csproj --configuration Release`

Skip tiers marked `none`. Each isolated `.csproj` build must succeed with **0 errors and 0 new warnings** (notably no `CS1591`).
If an isolated tier build fails, re-invoke `csharp-developer` once for that same tier with the compiler output before moving up;
if it still fails after the immediate retry, pass the compiler output forward to Stage 4.

### Stage 3b – Independent tests & pre-review docs (disjoint write scopes)

When the runtime supports parallel subagents, invoke these two in parallel (otherwise sequentially):

- **`test-engineer`** (`UnitTests` tier, skip if `none`): invoke with `prompts/spec-driven-test-synthesis.md`, the issue JSON,
  Execution Plan, `SOUL.md`, `rules/dotnet-architecture.md` and `review_findings: none`. Edits `tests/UAI.ZeroVP.UnitTests/` only,
  without mirroring `src/` implementation bodies.
- **`csharp-developer`** (`Docs` tier, skip if `none`): invoke with `prompts/csharp-layer-synthesis.md`, Execution Plan,
  `SOUL.md`, `rules/dotnet-architecture.md` and `review_findings: none`. Updates `README.md` (Czech *Endpointy* / *MCP Server*)
  and `src/UAI.ZeroVP.API/UAI.ZeroVP.API.http` **before** Stage 5 so `code-reviewer` audits code, tests and docs together.

### Pre-commit BOM & tier commits

After Stage 3b, on Windows run `powershell -NoProfile -ExecutionPolicy Bypass -File skills/issue-to-pr/scripts/verify-and-test.ps1 -SkipTests`
to enforce UTF-8 BOM on any `.cs` files edited or created by IDE tools and check `git diff --check`.
Then create one explicit-path commit per changed tier (`feat(...)` for `DTO`/`Data`/`API`, `test(...)` for `UnitTests`, `docs(...)` for `Docs`)
as described in `rules/git-workflow.md`.

## Stage 4 – Self-healing build & test loop (`qa-repair-agent`)

```bash
dotnet test UAI.ZeroVP.sln --configuration Release
```

On Windows, prefer the helper script which enforces UTF-8 BOM on changed `.cs` files, checks `git diff --check`,
and outputs structured diagnostics (supporting both English and Czech .NET SDK locales):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File skills/issue-to-pr/scripts/verify-and-test.ps1
```

The loop passes when **all** of these hold:

- the build has no errors (`error CSxxxx`) and no new warnings compared with `main` (in particular no `CS1591`);
- every test passes;
- the passed-test count is greater than or equal to the baseline plus the tests the plan added.

On failure, invoke `qa-repair-agent` with `prompts/compiler-test-reflection.md`, the issue JSON, the full diagnostic output,
the current `git diff main...HEAD`, the Execution Plan, `SOUL.md`, `rules/dotnet-architecture.md` and the cumulative attempt number `k` of 4. Then run the test command again.

- The workflow grants at most **4 repair attempts total** across the entire run (shared with Stage 5 re-verification and Stage 6 fallback).
  Record the cumulative attempt count; Stage 6 reports it.
- Because `csharp-developer` and `test-engineer` work independently, `qa-repair-agent` arbitrates mismatches against the GitHub issue JSON
  and `rules/dotnet-architecture.md`. It must never delete, skip or weaken an existing test or valid spec assertion.
- Commit each successful repair as `fix(...)` or `test(...)`.
- Still red when the 4-attempt budget is exhausted → ABORT. The local branch stays as it is for a human to inspect. Do not push it.

## Stage 5 – Adversarial semantic review loop (`code-reviewer`)

Invoke `code-reviewer` (read-only, Round 1 of 2) with `prompts/semantic-code-review.md`, the issue JSON, the Execution Plan,
`SOUL.md`, both rule files, `git log --oneline main..HEAD`, `git diff main...HEAD`, the Stage 4 test summary and `previous_review_report: none`.

- **`Verdict: APPROVED` (0 `BLOCKING` findings):** save `review_rounds` (`1` or `2`) and the *Acceptance Criteria Traceability* table,
  then proceed to Stage 6.
- **`Verdict: CHANGES_REQUESTED` on Round 1:**
  1. Route `BLOCKING` findings by `Owner`:
     - `Owner: csharp-developer` (`src/` and `Docs` findings) → invoke `csharp-developer` with the filtered `review_findings`.
     - `Owner: test-engineer` (`tests/` findings) → invoke `test-engineer` with the filtered `review_findings`.
     (Invoke only owners that have at least one `BLOCKING` finding; if both have findings, they may run in parallel.)
  2. Re-run `verify-and-test.ps1` (on Windows) or `dotnet test UAI.ZeroVP.sln --configuration Release`. If build/tests fail,
     re-enter Stage 4 within the remaining 4-attempt repair budget.
  3. Commit the review fixes by explicit path (`fix(...)`, `test(...)`, `docs(...)`).
  4. Re-invoke `code-reviewer` (Round 2 of 2) with the updated `git log`, `git diff`, test summary and Round 1 report.
- **Still `CHANGES_REQUESTED` after Round 2** → **ABORT** (`semantic review failed after 2/2 rounds`). Do not push.

## Stage 6 – Hygiene gates & PR release (`release-agent`)

1. **Hygiene & security gates** from `rules/git-workflow.md`:
   - `git diff --check main...HEAD` and UTF-8 BOM on every changed `.cs` file
     (on Windows: `powershell -NoProfile -ExecutionPolicy Bypass -File skills/issue-to-pr/scripts/verify-and-test.ps1 -CheckOnly -SkipTests`),
   - NuGet vulnerability scan (`dotnet list UAI.ZeroVP.sln package --vulnerable --include-transitive`).
   Any mechanical failure (BOM/whitespace) → hand once to `qa-repair-agent` if repair budget remains, commit and re-check (NuGet vulnerabilities always ABORT without upgrading packages). Still failing → **ABORT**.
2. **Release.** Invoke `release-agent` with `prompts/generate-pr.md`, issue number and title, branch name, the Execution Plan,
   `git log --oneline main..HEAD`, the final test summary, the baseline count, the cumulative repair attempts used,
   `review_rounds` and `traceability_summary` from `code-reviewer`'s `APPROVED` report. The release agent pushes the branch and opens the PR:

   ```bash
   git push -u origin feat/t2-<N>-<short-slug>
   gh pr create --base main --head feat/t2-<N>-<short-slug> --title "<title>" --body-file <temp file>
   ```

   The PR body must contain `Closes #<N>`. Never merge the PR: review and merge belong to the team.
3. **Connected PR review (optional).** Check whether `skills/csharp-reviewer/SKILL.md` exists in the repository.
   - If it exists, invoke `/csharp-reviewer` on the newly opened Pull Request (`#<PR>` or URL) so an automated `SOUL.md` review comment is posted on GitHub via `gh pr comment`.
   - If it does not exist yet, skip cleanly and record `PR Reviewer: skipped (skills/csharp-reviewer not installed)` in the final report.

Output of Stage 6: the PR URL (and optional PR reviewer comment URL).

## ABORT

On any failed gate:

1. Stop immediately. Run no later stage.
2. Do not push, do not open a PR and do not delete the branch.
3. Print a short report: the stage, the gate, the exact command and its last 30 lines of output,
   the branch name, the repair attempts used and review round reached.

## Final report

At the end of a successful run print:

```text
/issue-to-pr #<N> finished
Branch:            feat/t2-<N>-<short-slug>
Pull Request:      <URL>
Tests:             <passed>/<total> (baseline <baseline>)
Repair attempts:   <k>/4
Review rounds:     <r>/2 (APPROVED)
PR Reviewer:       <comment URL | skipped (skills/csharp-reviewer not installed)>
```
