# SQL verification redesign

Status: reduced hosted scope approved. Local fail-fast behavior remains a separate proposal.

## Problem

Workbench verifies database enforcement through SQL Server. Each local delivery run also
replays the full server inventory for edits that cannot affect database behavior. In the
supplier suite, a source sweep found 65 SQL test files and 233 fact or theory methods.
Forty-seven files open supplier contexts inside cases. Some negative cases post genuine
financial history even though the requested guard runs before SQL reads that history.

The local run on the November 30 checkout was stopped after 14 recorded whole-case timeouts
in supplier tests. A separate run allowed two correction cases to complete and checked their
financial evidence. Bill preview and commit took 12.7 and 25.0 seconds. Credit preview and
commit took 10.0 and 17.2 seconds. Those timings are observations from one host. The existing
30-second delivery budget still applies.

## Remove work before changing the gate

- Give each rule one primary test at its owning boundary. Remove synthetic financial owners
  when the shipped owner covers their outcomes. Keep HTTP and browser cases for behavior
  that requires those boundaries.
- Remove posted history from SQL admission cases when the guard executes before the history
  is consulted. Keep the real entry point, principal, and no-write checks. Use an otherwise
  valid request to establish that the narrower setup reaches the intended guard.
- For cases that genuinely require posted history, prepare it once per scenario and restore
  an isolated database for each mutating case. Retain distinct real-engine tests for grants,
  tenant isolation, transaction rollback, concurrency, migration, and recovery.
- Measure preview and commit independently in the production correction flow. Investigate
  retained commands that consume the case budget even when their preconditions are prepared.

## Required-gate change

Keep the full SQL gate before merge for server, migration, dependency, build, deployment,
verification, and unknown changes. Permit a reduced gate only for explicitly enumerated
inputs with no path to server behavior. Generated API contracts and shared configuration
use the full gate. Determine scope from the verified base and head. Missing or ambiguous
scope uses the full gate. Require the aggregate gate to validate the chosen scope and every
applicable result before succeeding. Keep the complete gate on pushes to `main`.

## Local follow-up

For local delivery, run the affected owner cases first. Start the full gate only after the
focused check passes. A failure in the full gate should finish the local run once the
failure record is written and owned resources are cleaned up. Complete failure inventories
remain available when explicitly requested.

## Acceptance evidence

- Map each removed case to the retained test and its independent regression. Exercise a
  meaningful wrong result at the retained boundary and verify that it is detected.
- Compare focused runs and the full gate on the same source and host conditions. Report
  history preparation, case duration, total wall time, and failures separately.
- Exercise gate selection for isolated client and documentation edits, SQL and server
  edits, mixed edits, renamed or deleted files, and unavailable comparison data. Verify
  that a falsely claimed reduced scope, failed required check, or missing result fails
  the aggregate check. Keep the full gate while that evidence is being collected.
