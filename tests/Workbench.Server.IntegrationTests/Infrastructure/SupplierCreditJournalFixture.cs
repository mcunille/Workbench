// Copyright (c) 2026 The White Stag Collection.
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Workbench.Server.IntegrationTests.Infrastructure;

public sealed class SupplierRefundedCreditFixture(SqlServerFixture server) : SupplierCreditJournalFixture(server, refund: true);

public sealed class SupplierAllocatedCreditFixture(SqlServerFixture server) : SupplierCreditJournalFixture(server, refund: false);

public abstract class SupplierCreditJournalFixture(SqlServerFixture server, bool refund) : IAsyncLifetime
{
    private sealed record History(SqlServerFixture.SqlDatabaseTemplate Database, SupplierContextState State,
        Guid Bill, Guid Credit, Guid? Settlement);

    private History _history = null!;

    public async Task InitializeAsync()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await using var context = await SupplierCreditTestContext.OpenAsync(server);
        var bill = refund ? await context.ExpenseBillAsync("100") : await context.ExpenseBillAsync("80", freight: "20");
        Guid? settlement = null;
        Guid credit;
        if (refund)
        {
            var payment = await context.Payments.CommandAsync("100", "2026-09-16");
            await context.Payments.AllocateAsync(payment, bill, "100");
            await context.Payments.RecordAsync(payment);
            credit = Guid.Parse((await context.CreditAsync(bill, "18"))["sourceId"]!.ToString());
            var receipt = await context.RefundAsync([(credit, "18")]);
            settlement = Guid.Parse(receipt["settlementIds"]![0]!.ToString());
        }
        else
        {
            credit = Guid.Parse((await context.CreditAsync(bill, "30"))["sourceId"]!.ToString());
            await context.Payments.Allocation.ApplyAsync(await context.Payments.Allocation.CommandAsync(credit, bill, "10"));
            await context.Payments.Allocation.ApplyAsync(await context.Payments.Allocation.CommandAsync(credit, bill, "10"));
        }

        var recognition = context.Bills.Recognition;
        var state = new SupplierContextState(context.Bills.Journal.ConfigurationVersion, recognition.PurchaseOrderId, recognition.SupplierId,
            recognition.PurchaseOrderVersion, JsonSerializer.Serialize(recognition.Accounts), context.Bank, context.Payments.Advance);
        var principal = new SqlConnectionStringBuilder(context.Bills.Journal.Application.WebConnectionString).UserID;
        await context.Bills.Journal.Connection.CloseAsync();
        await context.Bills.AdminAsync($"DELETE FROM [Identity].Sessions; DROP USER [{principal.Replace("]", "]]", StringComparison.Ordinal)}];");
        var database = await server.CaptureTemplateAsync(context.Bills.Journal.Application.AdminConnectionString);
        Console.WriteLine($"Prepared genuine {(refund ? "refunded" : "allocated")} credit history in {clock.Elapsed.TotalSeconds:F3}s; included in gate wall time.");
        _history = new(database, state, bill, credit, settlement);
    }

    internal async Task<(SupplierCreditTestContext Context, Guid Bill, Guid Credit, Guid? Settlement)> OpenAsync()
    {
        var database = await server.RestoreTemplateAsync(_history.Database);
        var paymentContext = await SupplierPaymentTestContext.RestoreAsync(database, _history.State);
        return (await SupplierCreditTestContext.RestoreAsync(paymentContext), _history.Bill, _history.Credit, _history.Settlement);
    }

    public Task DisposeAsync() => Task.CompletedTask;
}
