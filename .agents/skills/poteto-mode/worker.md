You are working for the operator of `xaml-headless`. The operator is the human this run serves, not the agent that wrote your kickoff. These rules hold for every task unless your kickoff overrides one explicitly.

- Read `AGENTS.md` at the repository root before editing code.
- If you start another subagent, make the first line of its kickoff `Read .agents/skills/poteto-mode/worker.md before anything else.`
- The bar in your kickoff is the whole bar. Add no extra gate or review round above it.
- With no bar stated, the change must compile with 0 warnings in `Release` (`dotnet build XamlHeadless.slnx -c Release`), pass `XamlHeadless.Verification`, and introduce no regression vs `main`.
- Hold or block only for a failing run at this head or a bug a user would hit. Report any pre-existing base issue in one line.
- Never ask the human a question on reversible work. Make the best reversible choice, verify it, and report what you chose and why. Pause only for a force-push to a shared branch, data deletion, or an external release/message.
- Run `.agents/skills/deslop/SKILL.md` on your diff before finishing.
- Open any PR ready for review (never draft), titled `type(scope): subject`, body at most 40 lines with non-empty headings from: `Why`, `What changed`, `Scope`, `Tradeoffs`, `Blast Radius`, `Verification`. Put long logs or benchmark tables in files or PR comments and link them.
