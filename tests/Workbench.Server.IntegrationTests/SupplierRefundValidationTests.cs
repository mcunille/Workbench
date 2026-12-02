// Copyright (c) 2026 The White Stag Collection.
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Workbench.Server.IntegrationTests.Infrastructure;
using Xunit;

namespace Workbench.Server.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class SupplierRefundValidationTests(SqlServerFixture sqlServer)
{
    [Fact]
    public async Task ReceiptReplayIsExactAndCannotChangeSettlementTargets()
    {
        // GIVEN two genuine advances and an actual receipt settling the first.
        await using var context = await SupplierCreditTestContext.OpenAsync(sqlServer);
        var first = await context.Payments.CommandAsync("100"); await context.Payments.RecordAsync(first);
        var second = await context.Payments.CommandAsync("100"); await context.Payments.RecordAsync(second);
        var firstId = Guid.Parse(first["paymentId"]!.GetValue<string>());
        var secondId = Guid.Parse(second["paymentId"]!.GetValue<string>());
        var command = await context.RefundCommandAsync([(firstId, "40")]);
        var request = Guid.NewGuid();
        var posted = await context.Bills.ExecuteAsync("RecordSupplierRefund", request, command);
        // WHEN the same request is retried THEN its exact committed result is returned.
        Assert.Equal(posted.ToJsonString(), (await context.Bills.ExecuteAsync("RecordSupplierRefund", request, command)).ToJsonString());
        // WHEN a different target is substituted THEN neither request nor source identity can be reused.
        command["settlements"]![0]!["itemId"] = secondId.ToString();
        command["settlements"]![0]!["expectedItemVersion"] = await context.Payments.Allocation.VersionAsync(secondId);
        Assert.Equal(51009, (await Assert.ThrowsAsync<SqlException>(() => context.Bills.ExecuteAsync("RecordSupplierRefund", request, command))).Number);
        Assert.Equal(51009, (await Assert.ThrowsAsync<SqlException>(() => context.Bills.ExecuteAsync("RecordSupplierRefund", Guid.NewGuid(), command))).Number);
        Assert.Equal(60m, await context.BalanceAsync(firstId));
        Assert.Equal(100m, await context.BalanceAsync(secondId));
        Assert.Equal(-160m, await context.BankBalanceAsync());
    }

    [Fact]
    public async Task InvalidGrossReceiptCannotCreatePartialMoney()
    {
        await using var context = await SupplierCreditTestContext.OpenAsync(sqlServer);
        var command = await RefundWithMissingTargetAsync(context);
        var before = await SupplierPaymentValidationTests.Counts(context.Payments);
        var validAmount = await Assert.ThrowsAsync<SqlException>(() => context.Bills.ExecuteAsync("RecordSupplierRefund", Guid.NewGuid(), command));
        Assert.Equal(51009, validAmount.Number);

        foreach (var amount in new[] { "0", "-1", "40.001", "40.00001", "1000000000000000000000000", "41" })
        {
            command["amount"] = amount;
            var error = await Assert.ThrowsAsync<SqlException>(() => context.Bills.ExecuteAsync("RecordSupplierRefund", Guid.NewGuid(), command));
            Assert.True(error.Number == 51000, $"Gross receipt amount {amount} returned SQL error {error.Number}.");
            Assert.Equal(before, await SupplierPaymentValidationTests.Counts(context.Payments));
            Assert.Equal(0, await context.Bills.ScalarAsync<int>("SELECT COUNT(*) FROM Purchasing.SupplierCashSources"));
        }
    }

    [Theory]
    [InlineData("excess", 51009)]
    [InlineData("predates", 51004)]
    [InlineData("stale", 51009)]
    public async Task RefundRequiresAvailableAssetAndCurrentVersion(string change, int expected)
    {
        // GIVEN a real deposit and a complete refund envelope.
        await using var context = await SupplierCreditTestContext.OpenAsync(sqlServer);
        var deposit = await context.Payments.CommandAsync("100", "2026-09-10"); await context.Payments.RecordAsync(deposit);
        var advance = Guid.Parse(deposit["paymentId"]!.GetValue<string>());
        var command = await context.RefundCommandAsync([(advance, change == "excess" ? "101" : "40")], change == "predates" ? "2026-09-09" : "2026-09-18");
        if (change == "stale") await context.RefundAsync([(advance, "10")]);
        var before = await context.BalanceAsync(advance);
        // WHEN capacity, source date, or the captured item version is invalid THEN money is unchanged.
        var error = await Assert.ThrowsAsync<SqlException>(() => context.Bills.ExecuteAsync("RecordSupplierRefund", Guid.NewGuid(), command));
        Assert.Equal(expected, error.Number);
        Assert.Equal(before, await context.BalanceAsync(advance));
    }

    [Fact]
    public async Task BackdatedRefundCannotConsumeFundingNeededAtLaterBoundary()
    {
        // GIVEN an advance partly committed to a later bill application.
        await using var context = await SupplierCreditTestContext.OpenAsync(sqlServer);
        var deposit = await context.Payments.CommandAsync("100", "2026-09-10"); await context.Payments.RecordAsync(deposit);
        var advance = Guid.Parse(deposit["paymentId"]!.GetValue<string>());
        var bill = await context.Payments.Allocation.BillAsync("100");
        await context.Payments.Allocation.ApplyAsync(await context.Payments.Allocation.CommandAsync(advance, bill, "50", "2026-09-20"));
        // WHEN a subsequently recorded cash return would invalidate that later application.
        var error = await Assert.ThrowsAsync<SqlException>(() => context.RefundAsync([(advance, "75")], "2026-09-18"));
        // THEN temporal capacity rejects without recording incoming cash.
        Assert.Equal(51009, error.Number);
        Assert.Equal(50m, await context.BalanceAsync(advance));
        Assert.Equal(-100m, await context.BankBalanceAsync());
    }

    [Theory]
    [InlineData("General")]
    [InlineData("Card")]
    [InlineData("ArchivedBank")]
    public async Task ReceiptFundingMustBeActualBankOrCash(string kind)
    {
        await using var context = await SupplierCreditTestContext.OpenAsync(sqlServer);
        var account = context.Bills.Recognition.Accounts["Prepayment"];
        if (kind != "General")
        {
            var created = await context.Bills.Journal.SaveAsync(Guid.NewGuid(), "CreateAccounts",
                kind == "Card" ? """[{"code":"REFCARD","name":"Card liability","type":"Liability","purpose":"CardLiability"}]"""
                    : """[{"code":"OLDBANK","name":"Unused old bank","type":"Asset","purpose":"Bank"}]""");
            account = Guid.Parse(JsonNode.Parse(created.Ids)![0]!.GetValue<string>());
            if (kind == "ArchivedBank") await context.Bills.Journal.SaveAsync(Guid.NewGuid(), "ArchiveAccount",
                """{"isArchived":true}""", account, created.Version);
        }
        var command = await RefundWithMissingTargetAsync(context);
        command["fundingAccountId"] = account.ToString();
        command["expectedFundingAccountVersion"] = (await context.Bills.ScalarAsync<Guid>($"SELECT Version FROM Accounting.Accounts WHERE Id='{account}'")).ToString();
        // WHEN a general, card, or archived bank account is offered THEN it cannot record actual incoming cash.
        var error = await Assert.ThrowsAsync<SqlException>(() => context.Bills.ExecuteAsync("RecordSupplierRefund", Guid.NewGuid(), command));
        Assert.Equal(51004, error.Number);
        Assert.Equal(0m, await context.BankBalanceAsync());
    }

    private static async Task<JsonObject> RefundWithMissingTargetAsync(SupplierCreditTestContext context)
    {
        var command = await context.RefundCommandAsync([]);
        command["amount"] = "40";
        command["settlements"]!.AsArray().Add(new JsonObject
        {
            ["itemId"] = Guid.NewGuid().ToString(),
            ["expectedItemVersion"] = "0x0000000000000001",
            ["amount"] = "40"
        });
        return command;
    }
}
