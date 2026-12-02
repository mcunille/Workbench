# Workbench

Make it exist first, you can make it good later. Ship one usable purchase workflow at a time.

- Reuse the existing [Azure installation](docs/operations/azure-deployment.md). Get separate approval for production operations.
- Treat the bot API as the primary interface. Derive tenant access from the authenticated caller on every purchase and receipt operation. Use a separate setup identity for schema changes.
- Keep the daily checks fast. Cover the purchase workflow and tenant isolation with disposable data.
