---
name: csharp-reviewer
description: "Reviews an open GitHub Pull Request of the UAI.ZeroVP repository against SOUL.md (layering, C# / .NET 10 conventions, tests, review boundaries) and posts a structured review comment on the PR. Use when the user runs `/csharp-reviewer #42`, `/csharp-reviewer 42` or `/csharp-reviewer <GitHub PR URL>`, asks to review a PR, or right after `/issue-to-pr` opens a PR."
---

# /csharp-reviewer – automated SOUL.md Pull Request review

This skill reviews one open GitHub Pull Request and posts the result as a PR comment:

```text
[1 Parse PR reference] -> [2 Ingest PR + linked issue + SOUL.md] -> [3 Read-only review] -> [4 Validate & post comment]
          |                              |                                   |                          |
          +------------------------------+------------- any failure --------+--------------------------+--> [ABORT: report, no comment]
```

You are the **orchestrator**. You collect the context with `gh` / `git`, delegate the review to the read-only
`csharp-pr-reviewer` subagent and post its report. You never review the code yourself and never change the repository.
The run is **unattended**: never ask the user for confirmation between stages.

## Files this skill uses

Links in this table are relative to this skill folder (`skills/csharp-reviewer/`).
All other paths and shell commands are relative to the repository root.

| Purpose | File |
| ----- | ----- |
| Agent constitution and review standard (always load) | [`../../SOUL.md`](../../SOUL.md) |
| Reviewer subagent | [`agents/csharp-pr-reviewer.md`](agents/csharp-pr-reviewer.md) |
| Review prompt template | [`prompts/review-pull-request.md`](prompts/review-pull-request.md) |

If any of these files is missing, ABORT with reason `skill incomplete: <path>`.

## Hard boundaries (`SOUL.md` §5)

- Never run `gh pr merge`, `gh pr review --approve`, `gh pr review --request-changes`, `gh pr close` or `gh pr edit`.
  The only GitHub write this skill performs is **one** `gh pr comment`.
- Never commit, push, check out, reset or stash. Never create, edit or delete files inside the repository.
- `Verdict: APPROVED` in the comment is an automated recommendation, not a formal GitHub approval. Humans approve and merge.

## Input

Accept exactly one Pull Request reference and normalise it to a number `<PR>`:

| Input form | Example | Parsed `<PR>` |
| ----- | ----- | ----- |
| Hash + number | `/csharp-reviewer #42` | `42` |
| Bare number | `/csharp-reviewer 42` | `42` |
| PR URL | `/csharp-reviewer https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/pull/42` | `42` |

Rules:

- Use the regex `^#?(\d+)$` for the first two forms and `github\.com/([^/]+/[^/]+)/pull/(\d+)` for the URL form.
- A URL whose `owner/repo` differs from `gh repo view --json nameWithOwner -q .nameWithOwner` → ABORT (`pull request belongs to another repository`).
- An issue URL (`/issues/<N>`), any other URL, or no number at all → ABORT (`invalid pull request reference`).
- A number that is an issue and not a PR makes `gh pr view` fail in Stage 2 → ABORT (`#<PR> is not a pull request`).

## Subagent execution

`agents/csharp-pr-reviewer.md` starts with YAML frontmatter (`name`, `description`, `tools`, `allowedCommands`, `EnableWriteTools: false`).
That frontmatter is the **single source of truth** for the subagent's tool scope. Never widen it.

Pick the first mode the current runtime supports:

1. **Antigravity (native subagents).** Register the subagent once with `define_subagent`
   (name and `EnableWriteTools: false` from the frontmatter, the agent file body as system instructions),
   then run it with `invoke_subagent`, passing the filled-in `prompts/review-pull-request.md` as the task.
2. **VS Code GitHub Copilot (agent mode) or Claude Code (`Task` tool).** Use the subagent tool: `agent/runSubagent` (*Run Subagent*) in Copilot, `Task` in Claude Code.
   The subagent does not see this conversation, so its prompt contains, in this order: the line
   `You are read-only. Do not create, edit or delete any file.`, the full agent file, `SOUL.md` and the filled-in prompt template.
3. **No subagent support.** Run Stage 3 yourself: load the agent file as your role, follow its read-only scope literally,
   then drop the role before Stage 4.

## Stage 1 – Pre-flight

1. `gh auth status` succeeds. Otherwise ABORT (`gh is not authenticated`).
2. Parse `<PR>` as described in *Input*.
3. Read `SOUL.md` from the repository root. Missing → ABORT (`SOUL.md not found`).

## Stage 2 – PR ingestion & context gathering

1. **PR metadata:**

   ```bash
   gh pr view <PR> --json number,title,body,state,isDraft,url,baseRefName,headRefName,headRefOid,files,commits
   ```

   ABORT if the command fails (`#<PR> is not a pull request`) or `state` is not `OPEN` (`pull request #<PR> is <state>`).
   Draft PRs are reviewed normally.
2. **Full unified diff:**

   ```bash
   gh pr diff <PR>
   ```

3. **Linked issue.** Search the PR body for GitHub closing keywords with the case-insensitive regex
   `\b(close[sd]?|fix(e[sd])?|resolve[sd]?)\s+#(\d+)\b`. For every match fetch:

   ```bash
   gh issue view <id> --json number,title,body,labels,state
   ```

   No match → `linked_issue: none`. The reviewer then skips acceptance-criteria traceability and records a `SUGGESTION`
   that the PR body has no `Closes #<id>`. A linked issue that cannot be fetched → keep going with `linked_issue: unavailable (#<id>)`.
4. **Head and base snapshot for full-file context.** Make the PR head commit and a fresh base branch readable without checking anything out.
   `pull/<PR>/head` only updates `FETCH_HEAD`, so the base branch is fetched separately to keep `origin/<baseRefName>` current.
   Keep the revision quoted: unquoted, Windows PowerShell parses `{commit}` as a script block and `git` exits with `129`.

   ```bash
   git fetch --no-tags origin "pull/<PR>/head"
   git fetch --no-tags origin "<baseRefName>"
   git cat-file -e "<headRefOid>^{commit}"
   ```

   The subagent then reads full files with `git show <headRefOid>:<path>` and the base with `git show origin/<baseRefName>:<path>`.
   If a fetch fails, continue: the reviewer falls back to the diff plus the files on the local checkout and states this in its Summary.
5. **UTF-8 BOM byte check.** The diff cannot show a missing BOM on an added file, and `U+FEFF` is often invisible or stripped in diff text,
   so check the leading bytes of every added or modified `.cs` blob at the PR head (same rule as `skills/issue-to-pr/scripts/verify-and-test.ps1`):

   ```bash
   git diff --name-only --diff-filter=AMR "origin/<baseRefName>...<headRefOid>" -- '*.cs' |
   while IFS= read -r f; do
     if [ "$(git cat-file blob "<headRefOid>:$f" | head -c 3 | od -An -tx1 | tr -d ' \n')" = "efbbbf" ]; then
       echo "OK $f"
     else
       echo "MISSING_BOM $f"
     fi
   done
   ```

   On Windows PowerShell pipelines re-encode native output, so redirect the blob through `cmd` and read raw bytes:

   ```powershell
   git diff --name-only --diff-filter=AMR "origin/<baseRefName>...<headRefOid>" -- '*.cs' | ForEach-Object {
       $tmp = [System.IO.Path]::GetTempFileName()
       cmd /c "git cat-file blob `"<headRefOid>:$_`" > `"$tmp`""
       $b = [System.IO.File]::ReadAllBytes($tmp)
       Remove-Item -LiteralPath $tmp
       if ($b.Length -ge 3 -and $b[0] -eq 0xEF -and $b[1] -eq 0xBB -and $b[2] -eq 0xBF) { "OK $_" } else { "MISSING_BOM $_" }
   }
   ```

   The output lines are `bom_check`. No `.cs` changes → `bom_check: no .cs files changed`. Step 4 failed → `bom_check: unavailable`.

## Stage 3 – Read-only review (`csharp-pr-reviewer`)

Fill in `prompts/review-pull-request.md` (replace every `{{...}}` placeholder) with the PR JSON, the diff, the linked issue JSON,
`SOUL.md`, the `bom_check` result, `head_sha` = `headRefOid` and `base_ref` = `baseRefName`, then invoke `csharp-pr-reviewer`.

## Stage 4 – Validate & post the review comment

1. **Validate the report** before posting. It must contain the sections *Summary*, *Layering Check*,
   *Code Quality & Test Findings* and *Verdict*, plus the lines `Blocking count: <n>`, `Suggestion count: <m>` and
   `Verdict: APPROVED | CHANGES_REQUESTED`. The verdict must be `APPROVED` if and only if `<n> == 0`.
   On a mismatch re-invoke `csharp-pr-reviewer` once with the violation named. A second invalid report → ABORT (`invalid review report`).
2. **Write the body to the OS temp directory, never inside the repository:**

   ```bash
   body_file="$(mktemp "${TMPDIR:-/tmp}/csharp-review-<PR>.XXXXXX")"
   ```

   On Windows PowerShell use `$bodyFile = [System.IO.Path]::GetTempFileName()` and write the body explicitly as UTF-8 without BOM,
   because `Set-Content` / `Out-File` in Windows PowerShell 5.1 default to ANSI or UTF-16LE and garble `->` and dashes:

   ```powershell
   [System.IO.File]::WriteAllText($bodyFile, $content, [System.Text.UTF8Encoding]::new($false))
   ```

   The body is the validated report followed by this footer:

   ```markdown
   ---
   <sub>Automated review by `/csharp-reviewer` against `SOUL.md` (head `<short head sha>`). This comment is not a formal GitHub approval; human review and merge remain with the team.</sub>
   ```

3. **Post it and clean up:**

   ```bash
   gh pr comment <PR> --body-file "$body_file"
   rm -f "$body_file"
   ```

   `gh pr comment` prints the comment URL. If posting fails, ABORT and print the report in the chat so it is not lost.

## ABORT

Stop immediately, post nothing, change nothing. Print the stage, the reason, the exact failed command and its last 30 lines of output.

## Final report

```text
/csharp-reviewer #<PR> finished
Pull Request:   <PR URL>
Linked issue:   #<id>[, #<id>...] | none
Findings:       <n> BLOCKING, <m> SUGGESTION
Verdict:        APPROVED | CHANGES_REQUESTED
Comment:        <comment URL>
```
