# Suppliers

Get the OpenAPI document from `/openapi/v1.json` on the running Workbench service. Each request under `/api/suppliers` uses an Identity bearer token.

ASP.NET Core Identity signs in the `admin` and `agent` accounts using the same flow. Each has its own password and user ID. The API checks that the account is still enabled and loads its tenant from Azure SQL before executing a supplier query.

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

1. Set `ConnectionStrings__Workbench` to a setup connection for a disposable SQL Server 2022 database. Apply [the supplier schema](../db/001-suppliers.sql), then run `dotnet tool restore` and `dotnet ef database update --project src/Workbench.Api` to create the Identity tables.
2. Set `Provisioning__TenantId` to a UUID and supply distinct `Provisioning__AdminPassword` and `Provisioning__AgentPassword` secrets of at least 16 characters. Run `dotnet run --project src/Workbench.Api -- --provision-accounts` once. Clear the provisioning secrets from the environment afterward.
3. Set `ConnectionStrings__Workbench` to the runtime connection. With a disposable local database, set `ASPNETCORE_ENVIRONMENT=Development`, then run `dotnet run --project src/Workbench.Api -- --urls http://localhost:8080`. Check `/health/ready`, then open `http://localhost:8080/openapi/v1.json`.

## Sign in

Send `POST /api/auth/login` with `{"email":"agent","password":"<agent password>"}`. Identity's login contract calls the username field `email`. The account names are `admin` and `agent`. Use `Authorization: Bearer <accessToken>` on supplier calls and send `{"refreshToken":"<refresh token>"}` to `POST /api/auth/refresh` when needed. Access tokens expire after 15 minutes and refresh tokens after one day. Both accounts can manage suppliers in their shared tenant.

Provisioning is an operator command. The public auth surface is sign-in and refresh. To revoke the agent's access, set `Enabled = 0` and replace its `SecurityStamp` and `ConcurrencyStamp` in one setup-identity update to `auth.AspNetUsers`. The API checks account status and the security stamp on every protected request.

For Azure, use the [Azure runbook](operations/azure-deployment.md) for schema cutover, runtime database grants, and the existing certificate binding.
