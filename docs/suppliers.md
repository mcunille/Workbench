# Suppliers

Get the OpenAPI document from `/openapi/v1.json` on the running Workbench service. Each request under `/api/suppliers` uses an HTTPS bearer token for its configured tenant.

ASP.NET Core authenticates the bot and requires a tenant claim before the request reaches the supplier endpoints. The service derives the tenant from that authenticated identity and passes it to each database query to scope the rows.

| Request | Behavior |
| --- | --- |
| `POST /api/suppliers` | Create a supplier. Send `name` and any optional details. |
| `GET /api/suppliers` | Find active suppliers. Supports `search`, `status=active\|archived\|all`, `offset`, and `limit` (maximum 100). |
| `GET /api/suppliers/{id}` | Get a supplier, including one that is archived. |
| `PATCH /api/suppliers/{id}` | Edit supplied fields. Omitted and null values keep existing fields. Send empty text to clear an optional text field or an empty array to clear the social links. |
| `POST /api/suppliers/{id}/archive` | Archive a supplier and keep its ID and details. |
| `POST /api/suppliers/{id}/restore` | Restore a supplier to the active list. |

Optional details are `contactName`, `email`, `phone`, `address`, `notes`, `website`, and `socialLinks`. Each social link has a `platform` and `url`. The URL can be a handle or a link. When supplied, the list replaces the earlier list and keeps its order.

Active names are unique within a tenant with case-sensitive comparison, matching GemInv. An archived name can be reused. Restoring an archived supplier returns `409` while an active supplier in the same tenant has that name. Archive and restore can be retried.

The supplier key is `(TenantId, Id)` so future purchase orders can reference the supplier within the same tenant. The UUID, contact fields, and ordered social links accommodate the GemInv data. A later import can map GemInv's deleted timestamp to `ArchivedAtUtc`.

## Run locally

1. Apply [the initial schema](../db/001-suppliers.sql) to a disposable SQL Server 2022 database. Use a setup identity to create the schema. The API identity needs `SELECT`, `INSERT`, and `UPDATE` on `dbo.Suppliers`.
2. Set `ConnectionStrings__Workbench` to the disposable database's connection string. For each bot, set `Bots__<name>__TenantId` and `Bots__<name>__TokenSha256`. Use the same tenant ID for bots that need shared access. Generate each bearer token as 32 random bytes encoded as 64 hex characters, then configure the SHA-256 hash of the token text. Give the raw token to its bot.
3. Run `dotnet run --project src/Workbench.Api -- --urls http://localhost:8080`. Check `/health/ready`, then open `http://localhost:8080/openapi/v1.json`.

For a local credential in PowerShell 7:

```powershell
$supplierToken = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
$env:Bots__Local__TenantId = [guid]::NewGuid().ToString()
$env:Bots__Local__TokenSha256 = [Convert]::ToHexString(
    [Security.Cryptography.SHA256]::HashData([Text.Encoding]::ASCII.GetBytes($supplierToken)))
```

For Azure the existing service uses `ConnectionStrings__Workbench` with its managed identity. Use the [Azure runbook](operations/azure-deployment.md) for schema cutover and deployment.
