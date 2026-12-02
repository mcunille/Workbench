# Workbench

Make it exist first, you can make it good later. Start with the [purchase workflow](PRODUCT.md) and ship one usable path at a time.

- Reuse the Azure service, SQL database, private receipt storage, and existing connections. Follow the [Azure runbook](docs/operations/azure-deployment.md) for deployment, recovery, or schema cutover. Get separate approval for production operations.
- Treat the bot API as the primary interface. Derive tenant access from the authenticated caller on every purchase and receipt operation. Use a separate setup identity for schema changes.
- Keep local iteration fast. Use disposable data and cover the purchase workflow and tenant boundary with a small set of checks. Add wider coverage when it addresses a concrete risk.
- Keep secrets and production data out of Git and test output. Preserve unrelated changes and review checkout tooling before running it.
