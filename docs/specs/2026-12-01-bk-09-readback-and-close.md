# BK-09 readback and period close

**Status: Implemented for Core.** The accounting export is available to authorized report readers.
Release close depends on implemented and verified BK-10 and BK-11.

## Question the requirements

The parent story requires exact trial balance, account journal and supplier reconciliation at the
same posting-date and UTC recorded-time cutoffs. Each amount must be traceable to immutable
journal and source identities, including later corrections. It also requires a release close that
accepts resolved discrepancies and retained evidence. BK-10 and BK-11 consume Core readback before
that close can ship. [PO-07 prerequisite stories](2026-09-20-po-07-deposits-and-payments.md#prerequisite-user-stories)

BK-02 already supplies trial balance and account journal. BK-06 supplies four-control supplier
reconciliation. The general ledger pages capture separate reads and can observe newly committed
entries between requests. Supplier cursors preserve their own journal and group ceilings. A
caller combining these routes can therefore assemble reports from different committed states,
even with identical timestamp filters. No existing route exports the joint evidence.
[Journal reports](../accounting.md#journal-read-apis),
[Supplier reports](../accounting.md#supplier-open-items-and-read-apis)

## Delete unnecessary work

Reuse the existing report calculations, role and data model. The first slice needs one response
that a bookkeeper can save, inspect and replay locally. It needs no new accounting UI, persisted
export jobs, data migration, or alternate report implementation. Keep the existing interactive
reads for browsing. The release close checklist belongs with the cutover and statement evidence
that can satisfy it.

## Simplify the Core export

Use `GET /api/beta/accounting/readback` with the existing inclusive `postingThrough` and UTC
`recordedThrough` semantics. Require `AccountingReportsRead` and a valid tenant session on each
request. Return a private, non-cacheable JSON attachment. Include the resolved cutoffs, currency
and scale when configured, whole-ledger trial balance, account journal lines, and all four supplier
control reconciliations. A saved file is the snapshot the bookkeeper can inspect later.

Capture one committed set of journal and supplier evidence inside the existing tenant accounting
coordination. Reuse the supplier snapshot's captured ceilings and evidence projections where
possible. Release database coordination before writing the download. Read trial balance and
account-journal data from that same captured set. Use exact decimal strings and derive balances
using existing exact arithmetic. The journal rows include account ID, journal ID, line ordinal,
source event and revision identities, posting date and recorded instant. Supplier amounts include
their movement or attribution identities and links to the relevant journal lines. Preserve
correction relationships available within the cutoff. Exclude private document bytes, source
payloads and credentials. Include existing incomplete-reconciliation diagnostics even when the
net difference is zero. An empty ledger has zero activity and leaves opening balances unverified.

Support one complete export or return a clear error before sending the attachment. The initial
budget allows up to 10,000 rows in each captured evidence set for journal lines, supplier groups,
movements and attributions. Capture uses the recorded-time cutoff before applying the posting-date
cutoff so that supplier validation can see related history. Oversized captures return HTTP 422.
Existing reports remain usable when an export exceeds that budget. Measure larger workloads before
raising the limit or changing the export interface.

## Run the Core pilot before optimizing or automating

Start with the documented September scenario in a disposable real-SQL fixture. Record these
expected results before writing production code. Use the existing journal and supplier reads as
the baseline, then request and inspect the saved export through authenticated HTTP.
[Historical allocation example](2026-09-20-po-07-workflow-and-release.md#allocation-dates-and-historical-availability)

| Claim | Observable result |
| --- | --- |
| Pre-allocation as recorded | Posting through September 16 and recording through September 19 yields Advances 100 and AP 150. |
| Allocation subsequently recorded | The same posting cutoff with recording through September 20 yields Advances 0 and AP 50. The export includes the allocation's September 16 posting date and September 20 recorded time. |
| Traceability and reconciliation | Independent sums of exported journal lines yield equal debits and credits. Supplier totals equal each control at the same cutoff. Every contribution resolves to the exported evidence identifiers. |
| Incomplete evidence | A missing or invalid attribution produces incomplete reconciliation, even when other differences offset it. |
| Concurrent posting | A write crossing capture is included as a whole or omitted as a whole. The journal and supplier sections agree on what is visible. |
| Authority | Report access works for the accounting reader. Revoked or missing report authority and an unrelated tenant cannot retrieve the original tenant's data. |

Replay the focused HTTP and SQL checks against current source. Record expected and observed
results and capture timing in the PR. Use cold and repeat timings to locate database versus
serialization cost before tuning. Keep durable coverage for the joint snapshot and export
authority, which the separate report tests cannot establish. Run the required delivery gates.

## Release close

After BK-10 verifies cutover and BK-11 delivers statement reconciliation, specify the authoritative
evidence each supplies and how the close checklist binds to it. Reuse BK-03 period locking and
receipt behavior. A release close must validate the reconciled ledger under the tenant lock or
check that its version still matches after obtaining the lock. Require resolved discrepancies and
durably retained evidence for that same cutoff. Test rejection of missing or stale evidence, a
race with posting, authorized retry, and later corrections posting in an open period. The
production close adapter, write route and grants require approval of that release design after
the prerequisites are available. [Period architecture](../architecture-accounting.md#atomic-journal-foundation)
