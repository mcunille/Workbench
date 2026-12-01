# Repository Guidance

## Workflow and authority

- Ground scenarios, limits, guards, paths, tests, criteria, and workflow gates in evidence such as a stated requirement, a domain invariant, a documented technical constraint, or an observed or reproducible failure.
- Apply the [five-step algorithm](docs/development-workflow.md#first-principles-the-five-step-algorithm) during design, implementation, and review. Proceed with requested in-scope work that preserves existing contracts and safeguards. Follow the [approval policy](docs/development-workflow.md#design-and-planning) for changes to architecture, durable contracts, or safeguards.
- Authorized implementation includes committing verified changes, pushing the branch, and opening or updating its ready-for-review PR and description against the base branch. Create a draft only when requested. Keep the branch and worktree for feedback.
- Obtain separate authorization to publish reviews, post comments, file issues, resolve review threads, merge, or operate production. Preserve applicable skill approval gates for those actions.
- Keep incidental cleanup small, directly related, and low-risk. Surface broader refactors and design tradeoffs separately with evidence and affected locations; obtain the required approval before filing issues. Preserve unrelated working-tree changes, and inspect logs and diffs before concluding work in another checkout is safe to discard.
- Preserve other checkouts' resources. Keep credential values out of chat, logs, command arguments, test output, diffs, generated artifacts, and Git history.

## Task routes

- Execution, debugging, completion claims: follow [execution and verification](docs/development-workflow.md#execution-and-verification).
- Module design: use `codebase-design`.
- Internal review, PR review, feedback, UI work, or test authoring: follow [skill routing](docs/development-workflow.md#internal-review-and-skills). To install or update a shared skill, follow [installed skill ownership](docs/development-workflow.md#skill-installation-and-ownership).
- Documentation audits or cleanup: use `doc-audit` and read [audit scope, bookkeeping, and skill ownership](docs/documentation-audits.md).
- Behavior changes, refactors, test edits, or verification: follow [test method](tests/README.md#test-method), including current-source evidence. Documentation-only and formatting-only changes use its affected-check guidance.
- Application changes or API generation: follow [CONTRIBUTING.md](CONTRIBUTING.md). Architecture or product contracts: locate the owner through [docs/README.md](docs/README.md).
- Large authored files: use the [file size guidance](CONTRIBUTING.md#file-size-guidance).
- Preview lifecycle: follow [setup](docs/setup.md). Credentials: follow [credential use](docs/setup.md#credential-use); existing `.env.dev` installations use [manual development](docs/operations/manual-development.md).
- Schema changes: follow [migration authoring and validation](docs/operations/database-migrations.md#authoring-and-validating-a-migration), including pre-PR consolidation and preview-data preservation.
- Visual PR evidence: follow [verification evidence](CONTRIBUTING.md#verification-evidence).
- Before executing or modifying checkout scripts, tool configuration, Impeccable, or hooks: review the [developer tooling trust boundary](docs/development-workflow.md#developer-tooling-trust-boundary).
