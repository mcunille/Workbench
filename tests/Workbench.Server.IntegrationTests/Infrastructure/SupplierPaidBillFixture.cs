// Copyright (c) 2026 The White Stag Collection.
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Workbench.Server.IntegrationTests.Infrastructure;

public sealed class SupplierEmbeddedBillFixture(SqlServerFixture server) : SupplierPaidBillFixture(server, embedPayment: true);

public sealed class SupplierStandaloneBillFixture(SqlServerFixture server) : SupplierPaidBillFixture(server, embedPayment: false);

public abstract class SupplierPaidBillFixture(SqlServerFixture server, bool embedPayment) : IAsyncLifetime
{
    private sealed record History(SqlServerFixture.SqlDatabaseTemplate Database, SupplierContextState State, Guid Bill, Guid Funding);
    private History _history = null!;

    public async Task InitializeAsync()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await using var context = await SupplierCreditTestContext.OpenAsync(server);
        await context.EnableBillCorrectionsAsync();
        var bill = await context.InvoiceOnlyBillAsync("300");
        var payment = await context.Payments.CommandAsync("300");
        if (embedPayment) await context.Payments.AllocateAsync(payment, bill, "300");
        await context.Payments.RecordAsync(payment);
        var funding = Guid.Parse(payment["paymentId"]!.GetValue<string>());

        var recognition = context.Bills.Recognition;
        var state = new SupplierContextState(context.Bills.Journal.ConfigurationVersion, recognition.PurchaseOrderId,
            recognition.SupplierId, recognition.PurchaseOrderVersion, JsonSerializer.Serialize(recognition.Accounts),
            context.Bank, context.Payments.Advance);
        var principal = new SqlConnectionStringBuilder(context.Bills.Journal.Application.WebConnectionString).UserID;
        await context.Bills.Journal.Connection.CloseAsync();
        await context.Bills.AdminAsync($"DELETE FROM [Identity].Sessions; DROP USER [{principal.Replace("]", "]]", StringComparison.Ordinal)}];");
        var database = await server.CaptureTemplateAsync(context.Bills.Journal.Application.AdminConnectionString);
        Console.WriteLine($"Prepared authentic bill and {(embedPayment ? "embedded" : "standalone")} payment in {clock.Elapsed.TotalSeconds:F3}s; included in gate wall time.");
        _history = new(database, state, bill, funding);
    }

    internal async Task<(SupplierCreditTestContext Context, Guid Bill, Guid Advance)> OpenAsync()
    {
        var payments = await SupplierPaymentTestContext.RestoreAsync(await server.RestoreTemplateAsync(_history.Database), _history.State);
        return (await SupplierCreditTestContext.RestoreAsync(payments), _history.Bill, _history.Funding);
    }

    public Task DisposeAsync() => Task.CompletedTask;
}
