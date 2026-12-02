# Keep client editing, recovery, and transport boundaries explicit

## Editing and recovery

For collection edits, archive, and restore, retain the proposed changes and original version after
an uncertain acknowledgment. Retry resends the original payload and version. A new attempt uses
a fresh version only after the user explicitly reviews the current saved record. Matching saved
values establish the current state, without proving which request committed. If another session
archives the item, preserve the open draft for reference and disable reconciliation against the
archived record.

Recovery text comes from explicitly supplied business fields. Credentials, request metadata
and authentication state must stay out of the copyable text. Preference changes still apply
for the current page if preference storage is unavailable.

Adopting newer inherited gem values must retain explicit tenant choices and their sources.
Adopting concurrency tokens is itself an unsaved edit even when the displayed values match.
A confirmed draft URL must preserve the mounted service-admin editor and its in-memory identity.
The service-admin catalog accepts server-owned cursors and requests pages on explicit continuation.
Synthetic gem fixtures are test data and must stay out of the reference catalog.

After a purchase document command is confirmed, only subsequent reads may be retried. Acquisition
editing starts a new attempt only after the user reviews the resolved outcome. Freeze and close
supplier workflows when a draft command captures its input. Load order history on demand in a
panel keyed by purchase ID so a different purchase gets its own selection and request state.

Compare committed purchase data against the proposed draft by stable entry and charge IDs.
Normalize decimal representations as strings to preserve large exact values. Retain invalid
source text as text in local comparisons and archived displays. Generated purchase labels are
display fallbacks and must never be persisted as user input.

## Transport

Resolve browser fetch at call time so generated and direct requests use the active transport.
Use fetch for the binary export response while retaining generated contract types for JSON.
The OpenAPI binary format is represented as a string in generated upload types, so the item
upload serializer sends the actual Blob.

Implementation owners are [recovery text](../src/Workbench.Client/src/RecoveryText.tsx),
[gem editing](../src/Workbench.Client/src/features/gemReference/GemTenantEditor.tsx),
[acquisition editing](../src/Workbench.Client/src/features/inventory/AcquisitionEditor.tsx),
[purchase history](../src/Workbench.Client/src/features/purchasing/OrderedPurchase.tsx),
[purchase comparison](../src/Workbench.Client/src/features/purchasing/PurchaseChanges.tsx),
[purchase documents](../src/Workbench.Client/src/features/purchasing/PurchaseDocuments.tsx),
and [client transport](../src/Workbench.Client/src/api).
