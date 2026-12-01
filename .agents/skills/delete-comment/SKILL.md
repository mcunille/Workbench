---
name: delete-comment
description: Audit and remove source comments in a Workbench path, preserve decision rationale in project documentation, and shrink the comment lint baseline.
---

# Delete comments

1. Inventory tracked source comments in the requested path. Use the language tokenizer for
   each format when available. Record file, original line, and review status. Count lines that
   contain only comment syntax and whitespace separately from inline comments. Mark comments
   read by compilers, generators, test runners, linters, or deployment tooling as directives
   and identify the consumer before considering a behavior-preserving replacement.
2. Check each prose comment against current code and tests. Classify it as **Tautology** if
   code already conveys its meaning, **Stale** if a current source contradicts it, **Excuse**
   if it defends confirmed implementation debt, or **Decision Record** if it captures a
   non-obvious constraint, tradeoff, or rationale. Leave unresolved comments pending.
3. Delete tautologies and stale prose. For each excuse, look for an existing issue or file a
   follow-up when authorized. Record the affected code, evidence, and expected fix in the
   issue so the justification survives deletion. Move decision rationale to the relevant
   maintained document under [docs](../../../docs). Use [specs](../../../docs/specs/README.md)
   for decisions needing a separate specification. Link new documents from the relevant index.
4. For production client TypeScript and TSX, remove each retired exception from
   [comment-ratchet.json](../../../src/Workbench.Client/comment-ratchet.json).
   This baseline matches exact comment text and occurrence count per file. Run
   `npm run lint --prefix src/Workbench.Client`. Use the owning generator for generated
   outputs and the affected checks for the languages touched.
5. Inspect the diff for behavior-sensitive comments and token boundaries. Report the number
   classified and removed, issue and documentation links, countable comment-only lines, and outstanding
   paths. Follow the [delivery rules](../../../docs/development-workflow.md) for the PR.
