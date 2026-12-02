# Workbench on Azure

Reuse the existing Container App, Azure SQL database, private Blob container and backup vault. Preserve managed identities, connection and secret references, private networking and DNS, certificate and ingress settings, and backup policies. Keep installation identifiers and approved parameters in the protected operations location.

The [Azure templates](../../infra/azure) record the existing foundation and workloads, including the old jobs and optional custom archive template. Use the web-only release procedure below for routine app image changes. Use the existing native Blob vault for backup. The [pre-reset Azure runbook](https://github.com/mcunille/Workbench/blob/b70a53a0d81e7b3084f4f48b9ddedd59ce74425f/docs/operations/azure-deployment.md) preserves the old setup, security, and recovery procedures and their source dependencies.

## Release the web service

1. Record the current serving revision, image digest, and ingress traffic. Confirm multiple-revision mode and confirm that traffic is pinned to an explicit revision before creating a candidate. Use the approved installation subscription and resource group.
2. Publish the new image to the existing registry and record its digest. Keep the inherited web container contract, including port 8080, `/health/live`, `/health/ready`, and the configured host, or account for a deliberate change in the candidate review.
3. After approval, copy the serving revision with the new web image. Use a unique revision suffix. This targets the Container App alone.

```powershell
az containerapp ingress traffic show --resource-group $group --name $app
az containerapp revision copy --resource-group $group --name $app --from-revision $servingRevision --container-name web --image $imageDigest --revision-suffix $suffix
az containerapp revision list --resource-group $group --name $app --output table
```

4. Verify the candidate on an authorized route. Check readiness, TLS, and SQL access under the web identity. Run the [supplier release gate](#supplier-release-gate) on a disposable target. For releases that expose purchases and receipts, also verify the purchase workflow and Blob access under the web identity.
5. After approval, route traffic to the verified revision and read it back.

```powershell
az containerapp ingress traffic set --resource-group $group --name $app --revision-weight "${candidateRevision}=100"
az containerapp ingress traffic show --resource-group $group --name $app
```

Use the same traffic command for a rollback when the old revision is compatible with the database and receipt storage. After an incompatible schema change, follow the paired recovery procedure before returning traffic to the old app. See [Azure revision management](https://learn.microsoft.com/azure/container-apps/revisions-manage) and [Azure traffic configuration](https://learn.microsoft.com/cli/azure/containerapp/ingress/traffic).

## Recover SQL and receipts together

- Read back the SQL point-in-time recovery policy and confirm a usable recovery point. Read back the [native Blob backup policy](azure-native-backup.md), its protected container, and a completed recovery point.
- Before destructive cutover, freeze the old app and all other writers. Switch the worker to a manual trigger, then verify that all active executions have drained before capturing the checkpoint. Record a recoverable SQL timestamp and matching receipt files and versions. Preserve the source revision and digest, schema version, provider binding, file manifest, and the certificate and key material needed to recover them. Prove the pair in an isolated restore.
- Restore SQL to an isolated database and Blob to an isolated storage account. Block ordinary workload access until recovery is validated. Use the pre-reset source and [paired recovery procedure](https://github.com/mcunille/Workbench/blob/b70a53a0d81e7b3084f4f48b9ddedd59ce74425f/docs/operations/azure-deployment.md#paired-checkpoint-and-isolated-azure-restore) for the old schema, including its restore guard, sanitation, and SQL-to-Blob reconciliation. Verify purchase references and receipt contents before switching connections or traffic.

## Replace the old schema

The schema reset is a separate production cutover. Prepare the new schema and access grants on a disposable database and run the release checks above. Obtain approval for downtime and destructive SQL. With the writers frozen, worker paused, and paired restore verified, apply the approved schema using setup authority and verify the managed identity's runtime permissions. Before switching traffic, confirm readiness and sign-in on the candidate revision and verify continued SQL and Blob protection.

From the repository root, restore the local EF tool and API dependencies before generating the SQL for the supplier and Identity tables. The design-time context requires a connection string. Script generation can use a placeholder for a local database and needs no real credentials.

```powershell
dotnet tool restore
dotnet restore src/Workbench.Api
$env:ConnectionStrings__Workbench = 'Server=localhost;Database=WorkbenchDesign;Integrated Security=true'
dotnet ef migrations script --idempotent --project src/Workbench.Api --output workbench-migration.sql
```

Review the generated script and apply it using a setup identity. For `sqlcmd`, use `-I -b` to enable quoted identifiers and stop on errors. Provision `admin` and `agent` using the [account setup instructions](../suppliers.md#run-locally) on an authorized host.

Grant the app identity `SELECT`, `INSERT`, and `UPDATE` on `dbo.Suppliers`, `SELECT` on the `auth` schema, `UPDATE` on `auth.AspNetUsers` for Identity sign-in and lockout, and `INSERT` on `auth.DataProtectionKeys` for key rotation. The web service uses the existing `DataProtection__CertificatePath`, format, password-file, and previous certificate settings. Preserve the certificate material with the database backups so replicas can read the same protected key ring.

## Supplier release gate

Use a disposable database and the candidate image with runtime permissions. Confirm that both accounts can sign in. Create, find, edit, archive, and restore a supplier through the API, checking that its ID stays the same. Then place one verification account in a second tenant and confirm that it can neither find nor edit the first tenant's supplier.
