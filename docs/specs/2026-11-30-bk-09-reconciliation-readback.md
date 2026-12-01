# BK-09 reconciliation readback and report export

**Status: Implemented (readback).** SQL-backed focused verification and preview exercise cover
the beta export. The full server verification gate remains outstanding. Production period close
depends on BK-10 cutover and BK-11 statement reconciliation.

The [PO-07 prerequisites](2026-09-20-po-07-deposits-and-payments.md#prerequisite-user-stories)
split BK-09 into core readback and release close. BK-02 and BK-03 already supply journal and trial
balance reads and the period-lock primitive. BK-06 and BK-08 supply supplier control reconciliation
and typed correction history. The remaining core requirement is an export that ties those numbers
to the same committed journal and supplier evidence.

## Core delivery

Add a tenant-wide download at `GET /api/beta/accounting/reconciliation-export` with the existing
`postingThrough` and `recordedThrough` filter syntax. The response is a UTF-8 JSON attachment with
`schemaVersion: 1` and private no-store caching. Require both
`AccountingReportsRead` and `AccountingReportsExport` on every request. Keep the existing browse
APIs and their pagination contracts.

Reuse the supplier reconciliation capture under the existing shared tenant accounting lock and
its journal and supplier group sequence ceilings. Resolve the default recorded cutoff from the
database clock after acquiring the lock. All sections use the same captured events. An event
appears only when both inclusive date predicates match, including events that correct earlier
activity. Release the lock before indexing, totaling or encoding captured data. Sequence ceilings
are internal capture mechanics. The file carries the two effective date cutoffs and the sequence
of each included journal or supplier group for ordering. Supplier movements use their group's
recorded time. The reconciliation validator flags movements with inconsistent stored timestamps.

The file contains the following sections:

| Section | Contents and trace |
| --- | --- |
| Cutoff and totals | Both date cutoffs, functional currency and scale when known, exact debit and credit totals, and the supplier reconciliation completeness and unresolved counts. |
| Trial balance | Per-account debit activity, credit activity and signed debit-minus-credit balance. The account ID joins each row to all of its journal lines in the file. |
| Journal | One record per journal, ordered by posting date and sequence, with its ID, source event ID, typed source and revision IDs, currency and scale, posting date, recorded time and lines ordered by ordinal. A line carries the account ID, version and posted label, debit and credit. Correction records link the original, reversal and any visible replacement journal. Recorded time and sequence support as-recorded ordering. |
| Supplier controls | AP, advances, supplier credit receivables and refund clearing by account and currency, with existing reconciliation amounts and discrepancy indicators. Include item, movement and attribution identities, dates and amounts needed to tie the controls to the journal ID and line ordinal. Include the available IDs for discrepancies, including movements or lines without a matching attribution. |

Compute the trial balance from the captured journal lines using exact arithmetic. Reuse the
existing supplier reconciliation validator for amounts and discrepancies. Advances and supplier
credit receivables match trial-balance debit-minus-credit. Negate AP and refund clearing control
amounts for the same comparison. Emit exact decimal strings at the applicable scale and retain
extra stored precision in discrepant evidence. Order supplier evidence by stable keys. Source IDs
support further investigation in the authorized read APIs. Private source payloads and supporting documents belong to the
[portable export design](https://github.com/mcunille/Workbench/issues/144).

Measure capture, lock hold time, allocation and encoding separately using representative
supplier histories before choosing an interactive export budget. Include all validation data
loaded by the capture in that measurement. Inventory export limits are specific to inventory
rows. If measurements establish an overload boundary, document its supported volume and return a
clear size error before response headers. A successful attachment includes the full requested
cutoff. Use the existing report retry and arithmetic-overflow problems. Honor cancellation
through capture and encoding. The download is generated on demand.

## Release close

Production close remains gated on BK-10 cutover and BK-11 bank, cash and card reconciliation.
Close acceptance still requires resolved discrepancies and retained reconciliation evidence.
Decide the close command and evidence contract once BK-10 and BK-11 define their evidence.

## Verification

- Recompute the trial balance from journal lines and the four supplier control totals from
  movements and attributions. Reuse the existing deposit, allocation, credit and refund histories.
  For the 100 deposit and 150 bill, verify that the September 16 posting cutoff produces
  Advances 100 and AP 150 before the application was recorded, then Advances 0 and AP 50 afterward.
- Demonstrate both date cutoffs around a reversal and replacement posted in a later period.
  Assert that the original remains traceable and that only eligible correction effects appear.
- Race a committed posting group with export capture. Assert that the entire group is either
  included or excluded across all sections. Compare with the existing report queries at the
  same date cutoffs against quiescent history.
- Verify denied export authority, tenant isolation, a complete download beyond one browse page,
  and timely cancellation. If measurements establish an output limit, verify rejection without a
  partial attachment. Confirm that an empty ledger and a deliberately incomplete supplier
  projection remain distinguishable from a reconciled opening position.
- Start with one persisted scenario that reconstructs the balances from the download. Make that
  and the cutoff, authorization and posting-race invariants automated regressions. Regenerate the
  API client and run the repository gates.
