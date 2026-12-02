# Test ownership and cost

Choose the cheapest boundary that can establish the behavior. Similar assertions at HTTP and SQL
boundaries are sometimes necessary: rejecting a request and preventing a direct database bypass
are different contracts. A browser should exercise browser behavior and representative complete
workflows, rather than repeat every lower-layer input permutation.

| Contract | Exhaustive owner | Integration evidence to retain |
| --- | --- | --- |
| Normalization, date/length rules, encoding | Pure server/client tests | Representative HTTP binding and rendered field errors |
| Routing, JSON, status codes, headers, authentication, CSRF | HTTP API tests | Browser cookie/login/navigation wiring |
| Tenant isolation, effective grants, constraints, transactions, competing writes | Real SQL under the intended principal | HTTP authorization and selected conflict/retry UI |
| Recovery manifest compatibility | Pure manifest-validation matrix | Physical SQL/blob recovery for distinct content paths |
| Migration preservation and compatibility | Real prior-schema upgrades | HTTP readiness transitions and rollback guards |
| Export all-pages/scope/tenant boundaries | API with real SQL | Scope selection and a native download for each format |
| Client cancellation, stale completion, transport failures | State/transport/component tests | Representative browser wiring failure and retry |
| Geometry, focus, history, scrolling, file input, media preferences | Browser tests | Component semantics and state transitions |

## Test method

Use TDD for new or changed behavior, including bug fixes: write a focused test first, run it,
and confirm it fails because the intended behavior is missing rather than because of a setup or
compilation error. Write the minimal implementation that makes it pass, then refactor while
keeping tests green. Cover important failure cases as well as successful behavior.

For behavior-preserving refactors, add missing characterization coverage before refactoring and
keep existing tests green; do not invent a failing requirement for unchanged behavior.

Use descriptive test names, readable setup, and assertions about observable behavior. Add comments
when a domain condition or subtle assertion needs explanation. This guidance governs comment
format for new or edited tests, including work based on older specs.

Use mutation testing to assess whether tests detect meaningful changes to behavior, especially
business rules, authorization, validation, and state transitions. Start with affected code using
available mutation tooling. Investigate surviving mutants and strengthen tests when they reveal
coverage or assertion gaps; document equivalent mutants and other justified exclusions rather than
chasing a blanket 100% score. If tooling is unavailable, report the coverage limitation; do not
claim mutation testing ran. Broader mutation runs and tooling or CI integration should be scoped
separately based on measured runtime.

Changes that do not affect behavior, such as documentation-only or formatting-only edits, do not
automatically require new tests. Run repository-required checks and affected verification. Broaden
or repeat testing when changes, failures, or unresolved risks justify it. Documentation-only changes
use affected documentation and guidance checks without requiring an application build or container
smoke run.

Verify artifacts built from the current source; do not use stale binaries or an unverified
`--no-build` result as evidence. For cross-layer application changes, run and exercise the affected
workflow and provide the local URLs. State unavailable checks and remaining coverage limits
explicitly. Follow [Contributing](../CONTRIBUTING.md) for application delivery gates; focused task
tests do not replace them.

## Client API fixtures

Service-admin transport tests reload the API module per simulated browser session to isolate
its antiforgery token cache. Gem reference transport tests give a tenant entry and a shared
entry the same ID to exercise origin-qualified requests. Multipart document fixtures deliberately
send an advisory MIME type that disagrees with the filename. These tests verify the bytes and
command sent by the client. Server validation owns content acceptance.

## Database setup

Use `SqlServerFixture.CreateMigratedDatabaseAsync` when the test needs the current schema as a
precondition. It restores an unseeded template created from the current run's migration assembly
into a unique database, then regenerates the tenant proof key. Credentials, identities, and data
remain isolated. This is not a shared mutable database.
Prepare that shared template during fixture initialization so its migration/bootstrap cost does
not consume the first domain test's case budget. Fixture preparation remains part of process
timing; fresh migration drills still create their own databases and execute their own migrations.

Use an empty database and explicit migrations when applying/upgrading/rolling back the schema is
the subject. Keep fresh migration-to-provisioning evidence as well as effective-permission tests.
Permission matrices that only need an already established current schema may use isolated clones.
Do not replace real SQL security, transaction, concurrency, or recovery evidence with mocks.

`SupplierScenarioFixture` prepares immutable supplier histories through production commands in
the collection's disposable SQL container. Each class fixture declares only its required histories;
the container caches each history once and prepares them serially before case bodies. A separate
immutable base captures the common supplier/account setup once, without financial history. Each
history starts from an independent clone of that base. Measure all cold preparation in process
and gate wall time: selecting fewer classes reduces startup, while the full gate can still need
all histories in each process. Cases
restore unique databases, regenerate proof keys, and create fresh contained principals, user
security stamps and sessions. Backups contain no contained web credential or live session;
mutable command nodes are parsed separately for each case. Cloning does not preserve query plans.
The 30-second case budget includes restoration and the asserted operations. Report-only cases
read prepared genuine history; correction, corruption, competing writes and physical recovery
remain inside their owning case bodies. Do not move an asserted transition into shared setup.

For independent rejection matrices, reuse a valid context while checking financial state after
every rejected command and proving a valid command still succeeds afterward. Keep cases that
change configuration in their own context. Concurrent exact retries and identical inputs with
interchangeable request IDs need one serial order; retain both orders when the competing inputs
or resulting state differ.

Do not give SQL-free parsing or cookie-configuration tests a SQL collection fixture. Prefer local
fixtures to an unconditional class lifecycle when only some cases use the initialized application.
Photo processor tests use a SQL-free collection that disables parallel execution: native image
policy and capacity are process-wide, including HTTP callers. Template backups remain unseeded
and disposable inside the run's SQL container; each application receives fresh authority and
identity material. Sharing mutable databases would invalidate isolation and race evidence.

See [CI verification](ci-verification.md) for gate scheduling and timing-data provenance.

## Browser setup

Keep large images and large datasets only where their size is part of the tested behavior. Use
small representative images for navigation or archival workflows, and deterministic intercepted
pages for viewport-specific pagination rendering. Keep at least one real server pagination journey
and real image preparation/upload coverage.

Install synthetic response routes before the first navigation that can request their data.
Waiting for a page heading does not establish that its live data and thumbnail requests have
finished; replacing response ownership afterwards can introduce timing-dependent failures.

Evidence screenshots are opt-in; geometry and accessibility assertions must run regardless of
capture settings. Safe failure diagnostics remain automatic. Keep destructive authentication
scenarios separate from reusable sessions and never weaken production rate limits for test speed.

The `live` project has one worker. Its ordinary journeys reuse primary/secondary sessions in
the live tenant; dedicated authentication tests use a separate tenant and uncached sessions.
The `intercepted` project owns synthetic page responses and rejects undeclared API requests.
Do not use `route.continue()`, `route.fetch()`, or direct API requests in that project to bypass
its boundary. Mixed journeys that need real uploads, downloads, or persistence remain live.

The retained owners for reduced browser setup are `InventorySearchTests` for real query/cursor
semantics, `ItemRestorationTests` for archive filtering and tenant boundaries, and
`ItemExportEndpointTests` for all-page export and archive scope. Browser tests retain one live
collection pagination journey, synthetic viewport/archive traversal, and a native download for
each export format. `photos.spec.ts` retains camera-sized image preparation; unrelated workflows
still upload real, smaller images.

## Measuring changes

Default local and CI gate tests have a maximum 30-second case budget. Server
facts and individual theory rows use the shared budgeted xUnit attributes;
keep test methods async so xUnit can enforce their timeout. Pure bodies yield
once before executing. Collection scheduling is serial inside each server
partition, with independent processes retaining gate concurrency. Playwright
uses a 30-second test timeout without longer case/file overrides; Vitest retains
its shorter default. Node infrastructure checks use `--test-timeout=30000`.
Discovery checks detect omitted server budgets and longer browser declarations;
the browser reporter also fails runs containing runtime timeout extensions.

The case budget does not include shared SQL/container/server startup. xUnit
reports a timeout failure but does not cooperatively cancel the test's pending
work; disposable fixture cleanup remains owned by the runner. Narrated media
recording scripts use separate configs and are outside the default test gate.

Record a before/after cohort for each optimization, with repetitions on the same host and comparable
cache/resource conditions. Include process wall time: xUnit case durations do not fully reflect
fixture startup, setup, or disposal. Keep build time separate when using verified current outputs.
Record full-gate timing as well as individual stages, which overlap and must not be added together.

Each CI server job and the full local verification command use two isolated test processes. The
[uncapped three-process probe and repeat](../docs/specs/2026-10-02-ci-test-work-results.md#approved-three-process-follow-up-and-repeat)
were reverted after the confirmation run failed server and browser deadlines; one passing run's
10m05s observed gain did not establish a reliable retained configuration. The unsuccessful
four-process experiment's SQL memory caps were removed with its resource-limit test: measured
headroom did not justify making those arbitrary values a fixture contract. CI retains 30-second
samples of host CPU counters, available memory, load and container
CPU/memory usage in
`server-evidence-*/ci-resources/samples.jsonl`. These samples supplement full-gate and partition
timings; predicted duration balance alone does not establish a performance improvement.

Map every removed or moved case to its remaining coverage owner. Preserve complete discovered
inventory checks and report intentional count changes. Use focused mutation probes for meaningful
security, isolation, validation, and state-transition assertions; report their actual scope rather
than implying a whole-suite mutation score.
Keep required correctness coverage in the delivery gate; moving it to nightly-only CI would weaken
the delivery contract. Advance controlled time only after the production deadline is registered;
observing an unrelated SQL lock wait does not establish that registration or the intended query.

On 2026-09-16, a single successful same-host Linux gate pair measured 474.80s at `7ccc216` and
389.27s at `46b187f` after ten test-efficiency changes (18.0% lower). Builds, shared-host pressure,
cache state and overlapping stages limit interpretation; cohort savings are not additive. Earlier
duration-balancing observations reduced predicted skew without establishing a robust wall-time
speedup. These are dated observations, not current performance or coverage claims; Git retains the
original detailed experiments. New optimizations still require their own comparable measurements.

On 2026-10-02, the [four-process experiment](https://github.com/mcunille/Workbench/actions/runs/37048110385)
at `a65bb0e` took 55m11s end to end, versus 49m52s for the successful
[two-process main baseline](https://github.com/mcunille/Workbench/actions/runs/37030188879).
The experiment's server stage took 3056.41s and had ten timeout failures among 1829 cases;
its browser stage also failed. It did not establish a speedup and four-way concurrency on one
runner was reverted. The 99 valid resource samples reported at least 4.76 GiB available memory,
1.37 GiB peak usage per bounded SQL container, 94.39% peak host CPU utilization, 16.05% weighted
I/O wait, and peak one-minute load 11.77 on four CPUs. Memory headroom alone did not establish
safe concurrency. Different hosted machines and cache conditions limit direct timing comparisons.

A separate same-host payment-setup snapshot probe preserved independent mutation and authentication,
and did not grant correction authority. First-use setup changed from 1.873s to 3.385s, warm setup
from 1.202s to 0.561s, and the complete test case from approximately 9s to 11s. Concurrent coverage
runs limit that single pair; the small setup saving did not justify retaining another snapshot
lifecycle. The experimental implementation and its test were reverted, with raw evidence retained
in ignored `artifacts/snapshot-experiment/` for this checkout. No existing test case was removed.

The subsequent [test deletion and class-routing batch](../docs/specs/2026-10-02-ci-test-work-results.md)
retired 15 cases and consolidated 15 more while retaining their guard probes and
transferred keepers. Measured main at `ce903ea` had 1834 cases; the batch had 1804. Complete local verification,
container smoke, and fresh serial coverage passed; line and branch loss stayed well
below 5%. Its successful hosted run took 41m15s, versus 37m05s for a newer successful
main run. The ten-minute goal is not demonstrated. The record maps removed owners,
accepted example losses, mutation evidence, changed coverage denominators and run limits.
## Coverage comparisons

Use identical source scopes, instrumentation, and runner settings before and after a test reduction.
The client coverage provider is pinned to the Vitest version; its scope includes production TypeScript
under `src/`, excluding tests and test support. The server collector targets `Workbench.Server` and
`Workbench.Database` when those assemblies are loaded. The integration-test report currently contains
`Workbench.Server`, including its C# migration definitions; the separate database CLI process is not
instrumented by that collector. Reports stay in ignored `artifacts/` directories.

```powershell
npm run test:run --prefix src/Workbench.Client -- --coverage --maxWorkers=1
dotnet test tests/Workbench.Server.IntegrationTests/Workbench.Server.IntegrationTests.csproj `
  --configuration Release --settings tests/coverage.runsettings --collect 'XPlat Code Coverage' `
  --results-directory artifacts/coverage/server
```

Compare line and branch percentages separately for each suite, and retain both the covered and total
counts. Coverage of C# SQL strings does not measure SQL engine branches; retain real database tests
and targeted fault probes for those contracts. Browser and standalone tooling tests provide separate
execution evidence and are not included in either code-coverage percentage. Count parameterized
rows as runnable cases; report script-level checks separately when no case-discovery runner exists.

The 2026-10-02 serial coverage runs passed 1828 baseline server cases and 1829 after adding the SQL
resource-limit test. The client runs each passed 512 cases. Common-source coverage did not decrease:

| Scope | Metric | Baseline covered/total | After covered/total |
| --- | --- | --- | --- |
| Client | Lines | 2747/3047 (90.15%) | 2747/3047 (90.15%) |
| Client | Branches | 3903/4720 (82.69%) | 3903/4720 (82.69%) |
| Server assembly | Lines | 92660/94223 (98.34%) | 92661/94223 (98.34%) |
| Server assembly | Branches | 5310/6779 (78.33%) | 5312/6779 (78.36%) |

These runs used identical collector settings and isolated output directories to prevent overlapping
collectors from modifying each other's binaries. The after report additionally listed a zero-hit
Database CLI assembly copied into its isolated output (405 lines, 378 branches); comparison excludes
that assembly to retain the baseline Server scope and matching denominators. This does not establish
coverage of the separately launched CLI. Raw reports and comparison calculations remain in ignored
`artifacts/coverage/` and `artifacts/ci-coverage-comparison.json`. These coverage results apply to the
resource-limit experiment, not to the reverted snapshot probe or the subsequent test deletion batch.

See [Contributing](../CONTRIBUTING.md) for required verification commands.

### September 2026 SQL setup and browser ownership measurements

Three focused SQL setup samples per revision on one Windows host measured these process times in seconds:

| Cohort | Before median (range) | After median (range) |
| --- | --- | --- |
| Validation | 31.27 (27.12–32.34) | 2.42 (2.37–2.46) |
| HTTP antiforgery | 25.93 (22.45–33.38) | 3.67 (3.30–4.02) |
| Current-schema SQL | 99.56 (72.33–103.56) | 71.20 (68.34–77.64) |

Eight validation and HTTP cases passed without network or a Docker socket. A fresh-bootstrap
negative control failed with `DockerUnavailableException`. Clone isolation still verifies
regenerated proof keys. The clone sample ranges overlap, and the cohorts do not measure
whole-suite savings. [SQL setup record](https://github.com/mcunille/Workbench/blob/797b12dd44ad65c837d49c2b55750f3a52b56c5a/docs/specs/2026-09-24-test-sql-setup-results.md)

Browser ownership moved from 111 live and 9 intercepted cases to 103 live and 17 intercepted
cases. Intercepted responses own responsive geometry. Live journeys still cover committed-save
retry, persistence across sessions and native downloads in both formats. The midpoint of two
complete browser runs per revision fell from 199.59s to 186.07s on the same host, a 13.52s
difference. These samples cannot predict CI timings. Removing a CSS minimum height caused no
detected regression at four widths. A separate loading-offset probe failed at all four.
[Browser ownership record](https://github.com/mcunille/Workbench/blob/797b12dd44ad65c837d49c2b55750f3a52b56c5a/docs/specs/2026-09-25-test-browser-ownership-results.md)

### September 2026 SQL case-budget measurement

The retained-closure SQL test uses a small genuine payment/application/reversal preview and
synthetic identities for the large boundary. At exactly 1,000 events it reaches the later
evidence-validation guard. At 1,001 it reaches the cap guard without changing the snapshot.
This preserves inclusive cap and guard-order coverage. A fully valid 1,000-event plan and its
serialization were deliberately dropped from the default gate. The grouped payment and application
tests retain every invalid input and its rejection and no-partial-evidence assertions, while
isolating state-dependent cases.

The final full gate passed in 30m17s on one Windows host under
verification run ID `ed39bdc33b4f4612af6542941328ca7d`. It used two server partitions, with no
server or browser case over 30 seconds. The 36m28s historical run used the same partition count
and encountered a browser startup failure. Separate case pruning and run-to-run
variation also contributed to the difference. The targeted SQL probes detected changes to both
cap boundaries, reversal counting, and the payment notes rejection. Playwright's runtime-budget
regression checks that extending a timeout fails the gate even when the test body passes.
