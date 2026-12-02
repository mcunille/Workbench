# Workbench

**Make it exist first, you can make it good later.**

Workbench keeps the record of what you bought, when, from whom, for how much, and with which receipts. A purchase order is the start of the workflow. Inventory can later receive directly from an order line and keep its purchase history.

## First release

1. Start a purchase order through Dot. Record the supplier, date, line items, quantities, currency, and agreed prices.
2. Attach the original receipt. Record the amount paid alongside the order total so later lookups can explain any difference.
3. Use Grok to look up the purchase and retrieve its receipt. Keep the API usable from both bots and make retried writes safe.

Deploy one service to the existing Azure host. Use its SQL database for tenant-scoped records and its private Blob container for receipt files. Build a UI as workflows call for it. Add a worker when there is a concrete task that needs to run outside a request.

The release is usable when the owner can save and retrieve a real purchase through both bots with their computer off. Before cutover, prove against disposable data that a second tenant cannot read or change the order or access its receipt. Keep the everyday check fast enough to run during each edit cycle.
