---
name: csharp-reviewer
description: Review an open GitHub Pull Request against SOUL.md and post a structured review comment on it.
argument-hint: "#<PR number> | <PR number> | <GitHub PR URL>"
agent: agent
---

# /csharp-reviewer

Run the Pull Request review workflow defined in [skills/csharp-reviewer/SKILL.md](../../skills/csharp-reviewer/SKILL.md).

1. Read [SKILL.md](../../skills/csharp-reviewer/SKILL.md) completely and follow it exactly. It is the only source of the workflow; this file only routes the slash command to it.
2. Also read [SOUL.md](../../SOUL.md) before Stage 1.
3. The PR reference is the text typed after `/csharp-reviewer` in the chat (for example `#42`, `42` or a full `.../pull/42` URL).
   If nothing was typed, ask once for ${input:pr:pull request number or URL} and then continue without further questions.
   Reject issue URLs and anything that is not a pull request of this repository, as SKILL.md describes.
4. You run in VS Code GitHub Copilot agent mode, so use subagent mode 2 from SKILL.md (*VS Code GitHub Copilot*):
   start `csharp-pr-reviewer` with the subagent tool and put the full agent file, `SOUL.md` and the filled-in prompt template into its prompt,
   starting with `You are read-only. Do not create, edit or delete any file.`
5. **Read-only guardrails.** Do not create, edit or delete any file in the repository, and do not commit, push, check out or merge.
   The only GitHub write allowed is one `gh pr comment <PR> --body-file <temp file>` with the body file in the OS temp directory.
   Never run `gh pr merge` or `gh pr review --approve` / `--request-changes`.
6. Do not ask for confirmation between stages. Stop only in the ABORT state defined in SKILL.md.
