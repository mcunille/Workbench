// Copyright (c) 2026 The White Stag Collection.
using System.Text.Json.Nodes;
using Workbench.Server.IntegrationTests.Infrastructure;
using Xunit;

namespace Workbench.Server.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class SupplierBillWithdrawalTests(PaidBillWithdrawalFixture history)
    : IClassFixture<PaidBillWithdrawalFixture>
{
    [Fact]
    public async Task ExplicitBillWithdrawalRestoresThePaidAdvanceWithoutTouchingCash()
    {
        // GIVEN a real paid invoice and its read-only withdrawal preview.
        var context = history.Context;
        var cash = await context.PaymentCashEvidenceAsync();
        var source = await context.BillSourceEvidenceAsync(history.Bill);

        // WHEN the owner withdraws the obligation without a replacement.
        await context.CorrectAsync("Bill", history.Command);

        // THEN the actual payment remains intact and its full amount becomes an advance.
        Assert.Equal(0m, await context.BalanceAsync(history.Bill));
        Assert.Equal(300m, await context.BalanceAsync(history.Advance));
        Assert.Equal(0m, await context.Bills.Recognition.BalanceAsync("Prepayment"));
        Assert.Equal(-300m, await context.BankBalanceAsync());
        Assert.Equal(cash, await context.PaymentCashEvidenceAsync());
        Assert.Equal(source, await context.BillSourceEvidenceAsync(history.Bill));
        await SupplierCorrectionFixture.AssertAttributionAsync(context.Payments);
    }
}

public sealed class PaidBillWithdrawalFixture(SqlServerFixture server) : IAsyncLifetime
{
    private SupplierCreditTestContext? context;
    internal SupplierCreditTestContext Context => context ?? throw new InvalidOperationException("The paid bill has not been prepared.");
    internal Guid Bill { get; private set; }
    internal Guid Advance { get; private set; }
    internal JsonObject Command { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        context = await SupplierCreditTestContext.OpenAsync(server);
        await context.EnableBillCorrectionsAsync();
        Bill = await context.InvoiceOnlyBillAsync("300");
        var payment = await context.Payments.CommandAsync("300");
        await context.Payments.AllocateAsync(payment, Bill, "300");
        await context.Payments.RecordAsync(payment);
        Advance = Guid.Parse(payment["paymentId"]!.GetValue<string>());
        Command = await context.CorrectionCommandAsync("Bill", Bill, null);
        // Use the same isolated database for the preview and withdrawal so its SQL plans stay warm.
        await context.CaptureBillCorrectionPlanAsync(Command);
    }

    public async Task DisposeAsync()
    {
        if (context is not null) await context.DisposeAsync();
    }
}
