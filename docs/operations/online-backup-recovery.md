# Online Azure backups and manual file reconciliation

**Backup selection:** the recorded production installation uses [native vaulted Blob backup](azure-native-backup.md).
Use that setup procedure for the accepted daily seven-day policy. The custom capture/expiration
system below is an alternative and is not deployed by choosing native backup. Both routes feed the
manual SQL-authoritative reconciliation procedure; native-restored bytes do not require custom catalogs.

Capture leaves production web, uploads and workers running. Recovery commands operate only on an
isolated restored database/store with writers stopped. Existing self-hosted/offline snapshot commands
remain supported and retain their confirmations.

## SQL-authoritative recovery policy

SQL owns records and blob references. Independently captured SQL and blob backups need not agree
at one instant: the operator accepts explicitly reported missing files during manual recovery,
with protected discrepancy reports and durable tenant-scoped notices. This preserves online backup
availability without pretending the result is an exact pair or silently losing files. Provider
access/enumeration failures cannot count as missing content. Blob names never create SQL records.

Capture cannot freeze production, clean up apparent live orphans, or initiate restore/failover.
Pending uploads and non-atomic inventory make live orphan deletion unsafe. Restore, sanitation,
loss acceptance and cutover remain manual. Preserve original source/backup stores; cleanup authority
applies only to verified unreferenced objects in the isolated recovered store. Keep recovery keys
independently recoverable for every retained dependency, with their versions but no secrets in catalogs.
When extending SQL retention, extend blob, catalog and key retention together to cover the recovery
window and collection/retry margin.

## Deploy and verify backup collection

Use a release containing `AddOnlineRecovery` and the backup command. Compile `infra/azure/backup.bicep`
and run `infra/azure/test-online-backup.ps1 -TemplateFile <compiled-template>`. The template references
existing production resources and creates a separate GRS account, one private endpoint/DNS association,
separate managed-identity Container Apps capture and expiration jobs, scoped roles and four alerts. It does not redeploy web/worker/SQL.
Create a reviewed parameter file containing the parameter values declared at the top of that template.
Use the exact deployed image digest and schema, and retain that image for recovery.

Before applying it, obtain approval for the resources, permissions and incremental cost. Account for
the endpoint's hourly charge, daily full blob-version copies, checks of retained copies, replication
traffic, execution and monitoring. Backups do not deduplicate across runs:
each catalog owns its copies, which makes independent retention and deletion safe. Cost grows with
retained source versions and capture frequency. Measure bytes and execution time; do not assume the
subscription budget stops spending.

On the first deployment set `enableSchedule=false`, `enableRetentionSchedule=false`, and `initializeProtection=true`. Set
`initializeProtection=false` on every subsequent deployment so the template does not attempt to
update a locked policy. The job starts Manual. It receives source Blob Data Reader,
control-plane Reader for SQL retention and the two storage accounts, and a custom destination blob
read/write role without deletion. Before capture, provision the narrow SQL export permission described
below. No mail identity, production write access, secret-read permission, or workload-control permission
is provisioned for the collector. Web and worker identities
receive no destination permission. The destination writer role is **not** inherently append-only;
locked storage immutability enforces non-replacement.

BK-07 capture also requires authoritative SQL inventory. In the database identified by
`Backup__SqlResourceId`, use a protected Entra administrator session to create the capture job's
system-managed identity as a database user and grant only the existing read-only export procedure:

```sql
CREATE USER [<capture-job-name>] FROM EXTERNAL PROVIDER;
GRANT CONNECT TO [<capture-job-name>];
GRANT EXECUTE ON OBJECT::Storage.ExportManifest TO [<capture-job-name>];
```

For an existing custom collector, pause its schedule for this upgrade, provision and verify this
permission, deploy the new image, then complete manual capture verification before resuming it.

Resolve the exact capture job identity before provisioning; do not reuse the registry-pull or
expiration identity. Entra resolution must identify its service principal unambiguously. Do not add
this user to web, worker, maintenance, operator or migrator roles, and do not grant table reads or
financial mutation procedures. `ExportManifest` executes as owner to return cross-tenant revision
identities and content hashes; it does not expose source documents or change SQL. The existing five-role
application principal manifest does not provision this separate collector user.

The collector derives the encrypted Azure SQL server/database connection from the SQL resource ID
and authenticates with its system-managed identity. Its existing private Container Apps environment
must resolve `<sourceSqlServerName>.database.windows.net` through the SQL private DNS zone and reach
the existing SQL private endpoint on TCP 1433 (plus the configured SQL redirect ports, if enabled).
Verify the environment's VNet/DNS/NSG path; do not enable public SQL access as a workaround. The backup
template references the existing environment and SQL deployment; it does not create another SQL
endpoint or grant database permissions. Missing identity, permission, network access or inventory
fails capture before publishing a catalog. Re-run manual capture before enabling its schedule.

The template creates a 37-day container immutability policy. Locking that policy is a separate,
explicitly approved Azure operation; it cannot subsequently be shortened or removed while protected
data remains. Review `az storage container immutability-policy show` and then use the documented
`lock` operation with its current ETag. Do not turn on protected append writes. Capture refuses an
unlocked/insufficient policy. Azure lifecycle deletion is not supported for immutable containers,
so this template deliberately has no lifecycle deletion rule. See [Azure lifecycle limitations](https://learn.microsoft.com/en-us/azure/storage/blobs/lifecycle-management-overview#known-issues-and-limitations).

Expiration uses `dotnet /opt/workbench/database/Workbench.Database.dll backup expire` in a separate job.
Its system identity has blob read/delete only on the archive container and control-plane Reader on
that archive account. It has no blob write, production access, SQL access, or immutability-policy
change authority. Container-level WORM remains the independent enforcement against deletion during
retention. Azure permits explicit blob deletion after time-based retention expires; extended policies
and legal holds still prevent deletion. See [immutable storage retention](https://learn.microsoft.com/en-us/azure/storage/blobs/immutable-storage-overview#time-based-retention-policies).

The command validates the private GRS archive, locked protection of at least 37 days, and absence of
blob versioning/soft-delete that would hide retained versions behind apparent deletion. It reads all
catalogs in the configured installation before deletion, rejects cross-run references or missing
retained objects, and preserves every unexpired catalog and its run. An expired run is eligible only
when every listed object and catalog was both created and last modified at least 45 days ago.
Abandoned runs with no catalog use the same age threshold. Deletes require the observed ETag;
objects are deleted before their catalog so interruptions remain retryable. Only BlobNotFound is an
idempotent deletion success; access, container, concurrency, WORM and legal-hold errors fail the job.
No policy is unlocked, shortened or removed.

Keep `enableRetentionSchedule=false` until hosted expiration verification is recorded. Local tests
cover age/reference selection and request conditions; they do not prove Azure deletion or billing.
On the first genuinely eligible aged capture, run expiration manually, verify removed expired bytes,
preserved unexpired bytes/catalogs, rejection under an active WORM policy/legal hold, and failure/stale
alert delivery. An early zero-deletion run verifies connectivity only. Never shorten production
retention to manufacture this evidence. Only then activate `enableRetentionSchedule=true` (default
05:00 UTC daily). Before that, cleanup is manual and storage keeps accumulating; there is no verified
automatic 45-day cost bound. Failure alerts require investigation, not weakening protection.

Run the job manually from the private environment after role propagation. Its command is:

```text
dotnet /opt/workbench/database/Workbench.Database.dll backup capture
```

The Bicep template supplies `Backup__*` environment settings, including installation, source/destination
bindings, original SQL resource ID, release digest/schema and recovery key version identifiers.
It uses the job's system identity. There is no connection string or secret in those settings.
The installation ID must match production `Storage__InstallationId`; the source account/container and
SQL resource ID must identify that same installation. The Azure adapter enumerates only that installation
prefix, and SQL manifest provider aliases must be `azure`; mixed or stale provider bindings fail capture.
The collector reads actual SQL retention and source versioning/soft-delete configuration. Source
retention must cover SQL retention plus two days. Catalog lifetime is that same interval (maximum 37
days). The job fails on missing protection or inconsistent bindings rather than silently reducing
coverage. Key identifiers refer to recovery material already exported and verified independently;
the collector cannot verify Bitwarden or export secrets. Keep those dependencies current on rotation.

A valid run checks retained unexpired catalog objects, reads the SQL manifest, inventories exact published source versions,
copies them create-only, reads back hashes and publishes a protected catalog. Each version copy is
bounded to 25 MiB, matching the application's current maximum. Larger future content requires an
explicit collector update. Capture uses a separate source adapter that addresses immutable versions
and has no delete operation. A missing Azure version ID signals protection drift. A retry verifies
an existing archive copy against the same source bytes. Staged/unrecognized objects are counted
separately. Enumeration covers an interval. An upload occurring later is eligible for the next run.
Each manifest tenant/revision must have an archived version whose verified digest and length exactly
match SQL. This includes financially protected removed or purged identities; logically disposed
identities are excluded by SQL. A required identity absent from enumeration or lacking matching bytes
is recorded as a `sql:<tenant>/<revision>` gap and yields `Incomplete`, including previously accepted
missing-file recovery dispositions. Such dispositions never turn missing bytes into a successful backup.
The manifest is read before enumeration; new uploads after that inventory remain eligible for a later run.
An enumerated version that disappears also yields `Incomplete`; access errors, timeouts and integrity
failures yield failure. Neither advances successful freshness. Expiration reports `BackupRetentionStatus` separately and cannot advance capture freshness.

BK-07 financial retention and this catalog window are separate controls. Frozen source-link deadlines
protect authoritative bytes; they do not retain every historical backup indefinitely. After explicit
disposal, older protected catalogs may still contain bytes until their own expiry. Recovery applies
the restored SQL disposition before users/workers resume and never presents disposed bytes as active.
The required SQL inventory is a read-only completeness boundary, not financial mutation authority.
Local tests exercise that boundary through a restricted export principal; hosted managed identity,
private DNS/network connectivity and Azure/WORM behavior still require the operational drills below.

Check all of:

- execution Succeeded and `OnlineBackupStatus` with `Outcome=IntegrityChecked`;
- the protected catalog and verified sample bytes through the private endpoint;
- the collector cannot delete production/destination data or overwrite a protected backup blob;
- current web readiness, a real write and scheduled worker execution remain operational during capture;
- the backup failure and 26-hour missing-success alerts deliver to the operations action group.

Then approve activation and deploy the same template with `enableSchedule=true`. The default schedule
is daily at 03:00 UTC; configure it explicitly for the installation. No restore is scheduled. Monitor
source protection/retention drift, catalog/object failures and stale collection. An execution failure
metric catches failures that cannot emit a final log. The log rule intentionally retains failure
evidence for its 26-hour window; inspect later successful executions before closing an incident.

## Manual recovery

1. Select the SQL recovery point and available catalog interval. Restore into a new isolated database
   using the [SQL recovery guard and sanitation procedure](database-backup-restore.md). Keep target
   web, workers, email and public routes disabled. Apply forward migrations using the release's
   migrator. Existing sessions must be invalidated by sanitation, independently of file-loss acceptance.
2. Provision a **different** recovered blob store; never reuse production or the backup archive.
   Configure the existing narrow SQL storage-maintenance identity and separate read permission for
   the archive plus write/delete permission only for the recovered store. Use an operator-controlled
   host with private network access. Archive materialization uses its system managed identity.
3. Download chosen catalog JSON files from the private backup container to a protected local directory.
   Use the Azure SDK/CLI with Entra login on that host; no SAS or storage keys are needed. A catalog is
   not a SQL backup. Do not edit its bindings or hashes. Expired catalogs are rejected by this command.
4. Create the configuration below outside Git, using the installation's original UUID. `Storage` is
   the recovered target, not the original source. Provide the original SQL resource ID from the backup
   catalog; it will differ from the isolated SQL connection. A filesystem target can use the existing
   `FileSystem` provider settings instead. `Recovery:Source:Storage` must reproduce the original configuration exactly, including UUID spelling; its alias is verified against SQL. The destination must be a separate container or a nonoverlapping filesystem root. Azure bindings use canonical account endpoints (`ACCOUNT.blob.core.windows.net`); custom DNS aliases and explicit private-link hostnames are rejected so they cannot conceal reuse of the source account/container. Original storage is never read or written by this validation.

```json
{
  "Storage": {
    "Provider": "Azure",
    "ContainerUri": "https://RECOVERED.blob.core.windows.net/workbench",
    "InstallationId": "ORIGINAL-INSTALLATION-UUID"
  },
  "Recovery": {
    "Source": { "Storage": {
      "Provider": "Azure",
      "ContainerUri": "https://ORIGINAL.blob.core.windows.net/workbench",
      "InstallationId": "EXACT-ORIGINAL-CONFIGURATION-UUID-TEXT"
    } },
    "ArchiveContainer": "https://BACKUP.blob.core.windows.net/backups",
    "OriginalSqlResourceId": "/subscriptions/SUB/resourceGroups/RG/providers/Microsoft.Sql/servers/ORIGINAL/databases/Workbench"
  }
}
```

5. Run the plan command. It materializes matching backup versions by SQL tenant/revision identity,
   source binding, length and digest, then writes a new report. Omit `--catalog-directory` only if the
   recovered bytes have already been materialized and verified through another manual procedure.
   The command verifies target isolation before writing provider bytes. A materialization retry
   preserves existing bytes and verifies the published copy.

```powershell
dotnet Workbench.Database.dll storage recovery-plan `
  --connection-file <isolated-maintenance-connection-file> --expected-database Workbench `
  --config-file <isolated-recovery-config.json> --offline-confirmation "OFFLINE Workbench" `
  --catalog-directory <protected-catalog-directory> --report-file <new-report.json>
```

Pending SQL revisions block the new workflow. Resolve them under the existing offline reconciliation
procedure before continuing; do not guess whether an interrupted upload committed. The new commands
require a sanitized restore generation and the pending blob-recovery gate. An empty restore with no
pending blob gate continues through the existing empty-manifest verification path.

6. Review `Missing` and `Orphans` in the report. It binds the installation, server/database, restore
   generation, target alias and complete SQL revision inventory. Missing/corrupt files retain their
   SQL records. Every SQL revision identity protects its object from orphan deletion, including
   retained, deletion-grace and purged history. Unknown files never create database records.
   The inventory concurrency token hashes the exact UTF-16LE bytes of the SQL `nvarchar` inventory.
7. Explicitly accept the report digest printed by planning. This applies manual cleanup **only to the
   recovered store**, persists the unavailable-file dispositions, relocates available SQL revisions
   to that target and completes its storage gate. It does not start services or cut over traffic.

```powershell
dotnet Workbench.Database.dll storage recovery-apply `
  --connection-file <isolated-maintenance-connection-file> --expected-database Workbench `
  --config-file <isolated-recovery-config.json> --offline-confirmation "OFFLINE Workbench" `
  --report-file <reviewed-report.json> --accept-report-sha256 <printed-SHA256>
```

Changed SQL inventory, target bytes or report contents require a new report and explicit acceptance.
Provider failures block completion and must not be reclassified as missing content. Interrupted
cleanup leaves recovery blocked; prepare a fresh report if its orphan set changed. Retrying an already
committed report returns its completed state without performing further changes.

8. Validate isolated readiness, authentication, a recovered file and an unavailable-file notice.
   Authorized users see a persistent explanation on affected photographs and may replace/remove them;
   downloads return HTTP 410 with code `file_unavailable_after_recovery`. Tenant authorization still
   applies before that response. Keep the protected report as the cross-tenant operator record.
   Validate restored-session rejection separately. Obtain approval before production cutover.

For later byte repair, use another guarded isolated recovery/reconciliation with an exact matching
backup version, or let the user create a replacement through the normal immutable revision workflow.
Do not edit published digests or delete SQL records to bypass the recovery gate. Older runtime images
do not understand missing-file dispositions; rolling back requires a separately validated compatible
release or isolated recovery, not dropping this migration.

## Evidence limits

Retain acceptance coverage for concurrent upload/replace/delete during collection; version races,
interruption and digest mismatch; stale report/generation/tenant/binding rejection; pending and
retained-reference protection; missing-file notices and restored-session rejection. A populated
cross-store recovery drill and real hosted alert/expiration checks require their own evidence.
The [production acceptance matrix](production-readiness.md) records remaining deployment limits.

Local tests and compiled templates are not hosted backup evidence. Record first manual collection,
role-denial checks, alert delivery, and manual recovery results for the actual deployed image.
Distinguish integrity-checked collection from a manually restore-verified outcome with or without
missing files. Geographic replication remains asynchronous; this workflow accepts and reports
inconsistency rather than claiming an exact cross-region pair or zero data loss.
