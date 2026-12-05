---
description: Implement a GitHub issue end to end (branch, C# code, tests, docs) and open a Pull Request without manual steps.
argument-hint: "#<issue number> | <issue number> | <GitHub issue URL>"
---

# /issue-to-pr

Run the autonomous issue-to-PR workflow defined in [skills/issue-to-pr/SKILL.md](../../skills/issue-to-pr/SKILL.md).

1. Read [SKILL.md](../../skills/issue-to-pr/SKILL.md) completely and follow it exactly. It is the only source of the workflow; this file only routes the slash command to it.
2. Also read [SOUL.md](../../SOUL.md), [rules/dotnet-architecture.md](../../skills/issue-to-pr/rules/dotnet-architecture.md) and [rules/git-workflow.md](../../skills/issue-to-pr/rules/git-workflow.md) before Stage 1.
3. The issue reference is: $ARGUMENTS (for example `#42`, `42` or a full issue URL).
   If it is empty, ask once for the issue number or URL and then continue without further questions.
4. You run in Claude Code, so use subagent mode 2 from SKILL.md with the Claude Code `Task` tool:
   start each subagent through `Task` and put the full agent file from `skills/issue-to-pr/agents/`, `SOUL.md`, both rule files,
   the filled-in prompt template from `skills/issue-to-pr/prompts/` and the stage input into its prompt.
   Claude Code cannot enforce `EnableWriteTools: false` for such a subagent, so for **both** `architect-planner` and `code-reviewer`
   start the prompt with `You are read-only. Do not create, edit or delete any file.`
5. Do not ask for confirmation between stages. Stop only in the ABORT state defined in SKILL.md.
6. In Stage 6 (connected PR review) run the `/csharp-reviewer` workflow from `skills/csharp-reviewer/SKILL.md` on the newly opened PR.
