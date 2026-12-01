// Copyright (c) 2026 The White Stag Collection.
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Workbench.Server.IntegrationTests.Infrastructure;
using Xunit;
using static Workbench.Server.IntegrationTests.AcquisitionEndpointTests;
using static Workbench.Server.IntegrationTests.ReconciliationExportTests;

namespace Workbench.Server.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class ReconciliationExportVolumeTests(ReconciliationExportVolumeScenarios scenarios)
    : IClassFixture<ReconciliationExportVolumeScenarios>
{
    [Fact]
    public async Task CompleteAttachmentMatchesPagedReportsAcrossAllFourControlsAtOneCutoff()
    {
        // GIVEN persisted deposits, a bill, credit and refund clearing with a corrected repayment.
        await using var scenario = await scenarios.OpenAsync("exportVolume");
        using var client = scenario.Context.Allocation.Journal.Application.CreateClient();
        await LoginAsync(client, AuthTestApplication.AdminEmail);

        // WHEN a cutoff includes more journals than the default browse page.
        using var file = await Download(client, "?postingThrough=2026-09-22");
        var report = file.RootElement;
        var recorded = report.GetProperty("recordedThrough").GetDateTimeOffset().ToString("O", CultureInfo.InvariantCulture);
        var cutoff = $"postingThrough=2026-09-22&recordedThrough={Uri.EscapeDataString(recorded)}";
        var first = await client.GetFromJsonAsync<JsonElement>($"/api/beta/accounting/journals?{cutoff}");
        Assert.Equal(50, first.GetProperty("items").GetArrayLength());
        var cursor = first.GetProperty("nextCursor").GetString();
        Assert.NotNull(cursor);
        var second = await client.GetFromJsonAsync<JsonElement>($"/api/beta/accounting/journals?{cutoff}&cursor={Uri.EscapeDataString(cursor)}");
        Assert.Null(second.GetProperty("nextCursor").GetString());

        // THEN the attachment includes both pages and reconstructs the four control balances from its evidence.
        Assert.Equal(JournalIds(first.GetProperty("items")).Concat(JournalIds(second.GetProperty("items"))).Order(),
            JournalIds(report.GetProperty("journals")).Order());
        Assert.Equal((50m, 100m), Reconstruct(report));
        var controls = report.GetProperty("supplierControls").EnumerateArray().ToDictionary(row => row.GetProperty("controlFamily").GetString()!);
        Assert.Equal(new[] { "Advance", "CreditReceivable", "Payable", "RefundClearing" }, controls.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("0.00", controls["CreditReceivable"].GetProperty("subledgerAmount").GetString());
        Assert.Equal("6.00", controls["RefundClearing"].GetProperty("subledgerAmount").GetString());
        var reconciliation = await client.GetFromJsonAsync<JsonElement>($"/api/beta/accounting/supplier-reconciliation?{cutoff}");
        Assert.True(reconciliation.GetProperty("isComplete").GetBoolean());
        Assert.Equal(controls.Count, reconciliation.GetProperty("controls").GetProperty("items").GetArrayLength());
        foreach (var row in reconciliation.GetProperty("controls").GetProperty("items").EnumerateArray())
            Assert.True(JsonElement.DeepEquals(controls[row.GetProperty("controlFamily").GetString()!], row));

        var trial = await client.GetFromJsonAsync<JsonElement>($"/api/beta/accounting/trial-balance?{cutoff}");
        Assert.True(JsonElement.DeepEquals(report.GetProperty("totals"), trial.GetProperty("wholeFilterTotals")));
        var accounts = report.GetProperty("trialBalance").EnumerateArray().ToDictionary(row => row.GetProperty("accountId").GetGuid());
        Assert.Equal(accounts.Count, trial.GetProperty("items").GetArrayLength());
        foreach (var row in trial.GetProperty("items").EnumerateArray())
        {
            var account = accounts[row.GetProperty("accountId").GetGuid()];
            foreach (var amount in new[] { "debitActivity", "creditActivity", "debitMinusCredit" })
                Assert.Equal(row.GetProperty(amount).GetString(), account.GetProperty(amount).GetString());
        }

        var original = RepaymentJournalId(report, scenario.Data["originalRepayment"]!.GetValue<string>());
        var replacement = RepaymentJournalId(report, scenario.Data["replacementRepayment"]!.GetValue<string>());
        var correction = Assert.Single(report.GetProperty("corrections").EnumerateArray(),
            row => row.GetProperty("originalJournalId").GetGuid() == original);
        Assert.Equal(replacement, correction.GetProperty("replacementJournalId").GetGuid());
    }

    private static IEnumerable<Guid> JournalIds(JsonElement rows) =>
        rows.EnumerateArray().Select(row => row.GetProperty("id").GetGuid());

    private static Guid RepaymentJournalId(JsonElement report, string source) =>
        Assert.Single(report.GetProperty("journals").EnumerateArray(),
            row => row.GetProperty("sourceKind").GetString() == "SupplierRefundRepayment" &&
                row.GetProperty("eventKind").GetString() == "RefundRepayment" &&
                row.GetProperty("sourceId").GetGuid() == Guid.Parse(source)).GetProperty("id").GetGuid();
}
