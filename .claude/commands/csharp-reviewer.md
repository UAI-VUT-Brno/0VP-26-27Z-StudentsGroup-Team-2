---
description: Review an open GitHub Pull Request against SOUL.md and post a structured review comment on it.
argument-hint: "#<PR number> | <PR number> | <GitHub PR URL>"
---

# /csharp-reviewer

Run the Pull Request review workflow defined in [skills/csharp-reviewer/SKILL.md](../../skills/csharp-reviewer/SKILL.md).

1. Read [SKILL.md](../../skills/csharp-reviewer/SKILL.md) completely and follow it exactly. It is the only source of the workflow; this file only routes the slash command to it.
2. Also read [SOUL.md](../../SOUL.md) before Stage 1.
3. The PR reference is: $ARGUMENTS (for example `#42`, `42` or a full `.../pull/42` URL).
   If it is empty, ask once for the pull request number or URL and then continue without further questions.
   Reject issue URLs and anything that is not a pull request of this repository, as SKILL.md describes.
4. You run in Claude Code, so use subagent mode 2 from SKILL.md with the Claude Code `Task` tool:
   start `csharp-pr-reviewer` through `Task` and put the full agent file, `SOUL.md` and the filled-in prompt template into its prompt,
   starting with `You are read-only. Do not create, edit or delete any file.`
5. **Read-only guardrails.** Do not create, edit or delete any file in the repository, and do not commit, push, check out or merge.
   The only GitHub write allowed is one `gh pr comment <PR> --body-file <temp file>` with the body file in the OS temp directory.
   Never run `gh pr merge` or `gh pr review --approve` / `--request-changes`.
6. Do not ask for confirmation between stages. Stop only in the ABORT state defined in SKILL.md.
