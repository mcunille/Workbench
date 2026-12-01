// Copyright (c) 2026 The White Stag Collection.
using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Workbench.Server.IntegrationTests.Infrastructure;
using Xunit;
using static Workbench.Server.IntegrationTests.AcquisitionEndpointTests;

namespace Workbench.Server.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class ReconciliationExportTests(SqlServerFixture sqlServer, ReconciliationExportScenarios scenarios)
    : IClassFixture<ReconciliationExportScenarios>
{
    private const string Path = "/api/beta/accounting/reconciliation-export";

    [Fact]
    public async Task DownloadReconstructsBalancesAndTracesAllocationsAtBothCutoffs()
    {
        // GIVEN a deposit and bill, followed by an allocation recorded after the captured instant.
        await using var scenario = await scenarios.OpenAsync("exportCutoffs");
        var before = DateTimeOffset.Parse(scenario.Data["before"]!.GetValue<string>(), CultureInfo.InvariantCulture);
        using var client = scenario.Context.Allocation.Journal.Application.CreateClient();
        await LoginAsync(client, AuthTestApplication.AdminEmail);

        // WHEN exporting the same posting date with two recorded-time cutoffs.
        var cutoff = Uri.EscapeDataString(before.ToString("O", CultureInfo.InvariantCulture));
        using var earlier = await Download(client, $"?postingThrough=2026-09-16&recordedThrough={cutoff}");
        using var current = await Download(client, "?postingThrough=2026-09-16");

        // THEN each download is internally balanced and shows only the eligible supplier activity.
        Assert.Equal((100m, 150m), Reconstruct(earlier.RootElement));
        Assert.Equal((0m, 50m), Reconstruct(current.RootElement));
        Assert.Equal(before, earlier.RootElement.GetProperty("recordedThrough").GetDateTimeOffset());

        // AND the file includes all matching journals even when browsing them requires pagination.
        using var browse = await client.GetAsync("/api/beta/accounting/journals?postingThrough=2026-09-16&pageSize=1");
        Assert.Equal(HttpStatusCode.OK, browse.StatusCode);
        using var page = JsonDocument.Parse(await browse.Content.ReadAsStringAsync());
        Assert.Single(page.RootElement.GetProperty("items").EnumerateArray());
        Assert.False(string.IsNullOrEmpty(page.RootElement.GetProperty("nextCursor").GetString()));
        Assert.Equal(3, current.RootElement.GetProperty("journals").GetArrayLength());
        using var unsupportedFilter = await client.GetAsync(Path + "?pageSize=1");
        Assert.Equal(HttpStatusCode.BadRequest, unsupportedFilter.StatusCode);
    }

    [Fact]
    public async Task CorrectionsAppearOnlyWhenBothCutoffsIncludeTheNewEvents()
    {
        // GIVEN a September posting and its October reversal and replacement.
        await using var controls = await JournalControlTestContext.OpenAsync(sqlServer);
        var original = await controls.Journal.PostAsync(await controls.Journal.CreateSourceAsync("300"),
            postingDate: new DateTime(2026, 9, 15));
        await controls.CloseAsync(new DateOnly(2026, 9, 1));
        var correction = await controls.CorrectAsync(original.JournalId, new DateOnly(2026, 10, 1), "280");
        using var client = controls.Journal.Application.CreateClient();
        await LoginAsync(client, AuthTestApplication.AdminEmail);

        // WHEN either cutoff excludes the correction THEN only the original can be traced.
        var before = Uri.EscapeDataString(correction.RecordedAtUtc.AddTicks(-1).ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        using var september = await Download(client, "?postingThrough=2026-09-30");
        using var earlier = await Download(client, $"?postingThrough=2026-10-31&recordedThrough={before}");
        foreach (var report in new[] { september.RootElement, earlier.RootElement })
        {
            Assert.Empty(report.GetProperty("corrections").EnumerateArray());
            var only = Assert.Single(report.GetProperty("journals").EnumerateArray());
            Assert.Equal(original.JournalId, only.GetProperty("id").GetGuid());
        }

        // WHEN both cutoffs include the correction THEN all three entries and their roles are linked.
        var recorded = Uri.EscapeDataString(correction.RecordedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        using var october = await Download(client, $"?postingThrough=2026-10-31&recordedThrough={recorded}");
        var journals = october.RootElement.GetProperty("journals").EnumerateArray()
            .Select(journal => journal.GetProperty("id").GetGuid());
        Assert.Equal(new[] { original.JournalId, correction.ReversalJournalId, correction.ReplacementJournalId!.Value }, journals);
        var link = Assert.Single(october.RootElement.GetProperty("corrections").EnumerateArray());
        Assert.Equal(correction.CorrectionId, link.GetProperty("id").GetGuid());
        Assert.Equal(original.JournalId, link.GetProperty("originalJournalId").GetGuid());
        Assert.Equal(correction.ReversalJournalId, link.GetProperty("reversalJournalId").GetGuid());
        Assert.Equal(correction.ReplacementJournalId, link.GetProperty("replacementJournalId").GetGuid());
    }

    [Fact]
    public async Task LinksPersistedSupplierPaymentReplacementOnlyWhenBothCutoffsIncludeIt()
    {
        // GIVEN a payment corrected with a replacement posted by the supplier command.
        await using var scenario = await scenarios.OpenAsync("mixed");
        var context = scenario.Context;
        var original = await context.Bills.ScalarAsync<Guid>("""
            SELECT j.Id FROM Accounting.JournalEntries j JOIN Accounting.SourceEvents s ON s.Id=j.SourceEventId
            JOIN Purchasing.SupplierPaymentCorrections c ON c.OriginalPaymentId=s.SourceId
            WHERE s.SourceKind='SupplierPayment' AND s.EventKind='Payment'
            """);
        var replacement = await context.Bills.ScalarAsync<Guid>("""
            SELECT j.Id FROM Accounting.JournalEntries j JOIN Accounting.SourceEvents s ON s.Id=j.SourceEventId
            JOIN Purchasing.SupplierPaymentCorrections c ON c.ReplacementPaymentId=s.SourceId
            WHERE s.SourceKind='SupplierPayment' AND s.EventKind='Payment'
            """);
        using var client = context.Allocation.Journal.Application.CreateClient();
        await LoginAsync(client, AuthTestApplication.AdminEmail);

        // WHEN either cutoff excludes the correction THEN the original has no correction link.
        var recorded = Uri.EscapeDataString(scenario.Data["before"]!.GetValue<string>());
        using var byRecordedTime = await Download(client, $"?recordedThrough={recorded}");
        using var byPostingDate = await Download(client, "?postingThrough=2026-09-19");
        foreach (var earlier in new[] { byRecordedTime, byPostingDate })
            Assert.DoesNotContain(earlier.RootElement.GetProperty("corrections").EnumerateArray(),
                row => row.GetProperty("originalJournalId").GetGuid() == original);

        // THEN the current attachment names the replacement journal already present in the file.
        using var current = await Download(client, "");
        var correction = Assert.Single(current.RootElement.GetProperty("corrections").EnumerateArray(),
            row => row.GetProperty("originalJournalId").GetGuid() == original);
        Assert.Equal(replacement, correction.GetProperty("replacementJournalId").GetGuid());
        Assert.Contains(current.RootElement.GetProperty("journals").EnumerateArray(),
            row => row.GetProperty("id").GetGuid() == replacement);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidSupplierEvidenceRetainsTheStoredValues(bool invalidPrecision)
    {
        // GIVEN a stored advance whose amount or attribution binding is inconsistent with its journal.
        await using var scenario = await scenarios.OpenAsync("exportCutoffs");
        var context = scenario.Context;
        var movement = await context.Bills.ScalarAsync<Guid>("""
            SELECT m.Id FROM Purchasing.SupplierItemMovements m JOIN Purchasing.SupplierOpenItems i
                ON i.TenantId=m.TenantId AND i.Id=m.ItemId WHERE i.Kind='Advance' AND m.EventKind='Open'
            """);
        var attribution = await context.Bills.ScalarAsync<Guid>(
            $"SELECT Id FROM Purchasing.SupplierControlAttributions WHERE MovementId='{movement}'");
        var group = await context.Bills.ScalarAsync<Guid>("SELECT TOP (1) Id FROM Purchasing.SupplierFinancialGroups ORDER BY Sequence DESC");
        var version = Guid.NewGuid();
        if (invalidPrecision)
            await context.Bills.AdminAsync($"""
                UPDATE Purchasing.SupplierItemMovements SET Amount=100.0012 WHERE Id='{movement}';
                UPDATE Purchasing.SupplierControlAttributions SET Amount=100.0012 WHERE Id='{attribution}';
                """);
        else
            await context.Bills.AdminAsync($"""
                UPDATE Purchasing.SupplierControlAttributions SET GroupId='{group}',AccountVersion='{version}' WHERE Id='{attribution}';
                """);
        using var client = context.Allocation.Journal.Application.CreateClient();
        await LoginAsync(client, AuthTestApplication.AdminEmail);

        // WHEN exporting THEN the discrepancy keeps the stored amount and identifiers.
        using var file = await Download(client, "");
        Assert.False(file.RootElement.GetProperty("supplierReconciliationComplete").GetBoolean());
        var evidence = file.RootElement.GetProperty("supplierEvidence");
        var storedMovement = Assert.Single(evidence.GetProperty("movements").EnumerateArray(), row => row.GetProperty("id").GetGuid() == movement);
        Assert.False(storedMovement.GetProperty("hasValidEvidence").GetBoolean());
        var storedAttribution = Assert.Single(evidence.GetProperty("attributions").EnumerateArray(), row => row.GetProperty("id").GetGuid() == attribution);
        if (invalidPrecision)
        {
            Assert.Equal("100.0012", storedMovement.GetProperty("amount").GetString());
            Assert.Equal("100.0012", storedAttribution.GetProperty("amount").GetString());
        }
        else
        {
            Assert.NotEqual(storedMovement.GetProperty("groupId").GetGuid(), group);
            Assert.Equal(group, storedAttribution.GetProperty("groupId").GetGuid());
            Assert.Equal(version, storedAttribution.GetProperty("accountVersion").GetGuid());
        }
    }

    [Fact]
    public async Task DownloadRequiresReportAndExportAuthorityAndStaysInTheRequestingTenant()
    {
        // GIVEN one tenant with supplier activity and a separate authorized tenant with no activity.
        await using var scenario = await scenarios.OpenAsync("exportCutoffs");
        var application = scenario.Context.Allocation.Journal.Application;
        await using var admin = new SqlConnection(application.AdminConnectionString);
        await admin.OpenAsync();
        await using (var grant = new SqlCommand("""
            INSERT [Identity].UserRoles(TenantId,UserId,RoleId)
                SELECT TenantId,@user,RoleId FROM Administration.AccountingRoles WHERE TenantId=@tenant AND Kind='Reader'
            """, admin))
        {
            grant.Parameters.AddWithValue("@tenant", JournalTestContext.OtherTenantId);
            grant.Parameters.AddWithValue("@user", AuthTestApplication.OtherTenantUserId);
            await grant.ExecuteNonQueryAsync();
        }
        using var other = application.CreateClient();
        await LoginAsync(other, "other@example.com");

        // WHEN the empty tenant exports THEN identifiers and balances from the active tenant are absent.
        using var empty = await Download(other, "");
        var report = empty.RootElement;
        Assert.Empty(report.GetProperty("journals").EnumerateArray());
        Assert.Empty(report.GetProperty("supplierEvidence").GetProperty("movements").EnumerateArray());
        Assert.Equal(0m, Amount(report.GetProperty("totals"), "debit"));

        // WHEN either permission is removed from the same session THEN the attachment is forbidden.
        await using var change = new SqlCommand("""
            UPDATE claims SET ClaimValue='AccountingReportsExport'
            FROM [Identity].RoleClaims claims
            JOIN Administration.AccountingRoles roles ON roles.TenantId=claims.TenantId AND roles.RoleId=claims.RoleId
            WHERE claims.TenantId=@tenant AND roles.Kind='Reader' AND claims.ClaimValue='AccountingReportsRead';
            """, admin);
        change.Parameters.AddWithValue("@tenant", JournalTestContext.OtherTenantId);
        await using (var revoke = new SqlCommand("""
            DELETE FROM [Identity].RoleClaims WHERE TenantId=@tenant AND ClaimValue='AccountingReportsExport';
            """, admin))
        {
            revoke.Parameters.AddWithValue("@tenant", JournalTestContext.OtherTenantId);
            await revoke.ExecuteNonQueryAsync();
        }
        using var browse = await other.GetAsync("/api/beta/accounting/journals");
        Assert.Equal(HttpStatusCode.OK, browse.StatusCode);
        using var withoutExport = await other.GetAsync(Path);
        Assert.Equal(HttpStatusCode.Forbidden, withoutExport.StatusCode);
        await change.ExecuteNonQueryAsync();
        using var withoutRead = await other.GetAsync(Path);
        Assert.Equal(HttpStatusCode.Forbidden, withoutRead.StatusCode);
    }

    [Fact]
    public async Task MissingAttributionPreservesJournalAndMovementIdentitiesForInvestigation()
    {
        // GIVEN a recorded advance whose control attribution is missing.
        await using var scenario = await scenarios.OpenAsync("exportCutoffs");
        var context = scenario.Context;
        var movement = await context.Bills.ScalarAsync<Guid>("""
            SELECT m.Id FROM Purchasing.SupplierItemMovements m
            JOIN Purchasing.SupplierOpenItems i ON i.TenantId=m.TenantId AND i.Id=m.ItemId
            WHERE i.Kind='Advance' AND m.EventKind='Open'
            """);
        var journal = await context.Bills.ScalarAsync<Guid>(
            $"SELECT JournalId FROM Purchasing.SupplierControlAttributions WHERE MovementId='{movement}'");
        await context.Bills.AdminAsync($"DELETE Purchasing.SupplierControlAttributions WHERE MovementId='{movement}'");
        using var client = context.Allocation.Journal.Application.CreateClient();
        await LoginAsync(client, AuthTestApplication.AdminEmail);

        // WHEN exporting THEN the report identifies the incomplete control and the uneven evidence.
        using var download = await Download(client, "");
        var report = download.RootElement;
        var evidence = report.GetProperty("supplierEvidence");
        Assert.False(report.GetProperty("supplierReconciliationComplete").GetBoolean());
        Assert.Contains(evidence.GetProperty("unresolvedJournalLines").EnumerateArray(),
            line => line.GetProperty("journalId").GetGuid() == journal);
        Assert.Contains(evidence.GetProperty("movements").EnumerateArray(),
            row => row.GetProperty("id").GetGuid() == movement && !row.GetProperty("hasValidEvidence").GetBoolean());
        Assert.DoesNotContain(evidence.GetProperty("attributions").EnumerateArray(),
            row => row.GetProperty("movementId").GetGuid() == movement);
    }

    internal static async Task<JsonDocument> Download(HttpClient client, string query)
    {
        using var response = await client.GetAsync(Path + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.Private);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    internal static (decimal Advance, decimal Payable) Reconstruct(JsonElement report)
    {
        Assert.Equal(1, report.GetProperty("schemaVersion").GetInt32());
        Assert.True(report.GetProperty("supplierReconciliationComplete").GetBoolean());
        var journals = report.GetProperty("journals").EnumerateArray().ToArray();
        var journalSources = journals.ToDictionary(j => j.GetProperty("id").GetGuid(), j => j.GetProperty("sourceEventId").GetGuid());
        Assert.DoesNotContain(Guid.Empty, journalSources.Values);
        var lines = journals.SelectMany(j => j.GetProperty("lines").EnumerateArray()
            .Select(l => (JournalId: j.GetProperty("id").GetGuid(), Line: l))).ToArray();
        var debit = lines.Sum(row => Amount(row.Line, "debit"));
        var credit = lines.Sum(row => Amount(row.Line, "credit"));
        Assert.Equal(debit, credit);
        Assert.Equal(debit, Amount(report.GetProperty("totals"), "debit"));
        Assert.Equal(credit, Amount(report.GetProperty("totals"), "credit"));
        var accounts = lines.GroupBy(row => row.Line.GetProperty("accountId").GetGuid()).ToDictionary(group => group.Key,
            group => group.Sum(row => Amount(row.Line, "debit") - Amount(row.Line, "credit")));
        var trialBalance = report.GetProperty("trialBalance").EnumerateArray().ToArray();
        Assert.Equal(accounts.Count, trialBalance.Length);
        foreach (var account in trialBalance)
            Assert.Equal(accounts[account.GetProperty("accountId").GetGuid()], Amount(account, "debitMinusCredit"));

        var evidence = report.GetProperty("supplierEvidence");
        var movements = evidence.GetProperty("movements").EnumerateArray().ToDictionary(m => m.GetProperty("id").GetGuid());
        var attributions = evidence.GetProperty("attributions").EnumerateArray().ToArray();
        var items = evidence.GetProperty("items").EnumerateArray().ToDictionary(row => row.GetProperty("id").GetGuid());
        var linesById = lines.ToDictionary(row => (row.JournalId, row.Line.GetProperty("ordinal").GetInt32()), row => row.Line);
        foreach (var attribution in attributions)
        {
            var journalId = attribution.GetProperty("journalId").GetGuid();
            var ordinal = attribution.GetProperty("ordinal").GetInt32();
            var movement = movements[attribution.GetProperty("movementId").GetGuid()];
            Assert.Equal(journalSources[journalId], movement.GetProperty("sourceEventId").GetGuid());
            Assert.Equal(linesById[(journalId, ordinal)].GetProperty("accountId").GetGuid(), attribution.GetProperty("accountId").GetGuid());
        }

        var controls = report.GetProperty("supplierControls").EnumerateArray().ToDictionary(c => c.GetProperty("controlFamily").GetString()!);
        foreach (var control in controls.Values)
        {
            var account = control.GetProperty("accountId").GetGuid();
            var posted = accounts[account];
            Assert.Equal(control.GetProperty("controlFamily").GetString() is "Payable" or "RefundClearing" ? -posted : posted,
                Amount(control, "journalAmount"));
            Assert.Equal(attributions.Where(a => a.GetProperty("accountId").GetGuid() == account).Sum(a => Amount(a, "amount")),
                Amount(control, "subledgerAmount"));
            var family = control.GetProperty("controlFamily").GetString();
            Assert.Equal(movements.Values.Where(move => items[move.GetProperty("itemId").GetGuid()]
                .GetProperty("kind").GetString() == family).Sum(move => Amount(move, "amount")), Amount(control, "subledgerAmount"));
        }
        return (Amount(controls["Advance"], "subledgerAmount"), Amount(controls["Payable"], "subledgerAmount"));
    }

    private static decimal Amount(JsonElement row, string key) =>
        decimal.Parse(row.GetProperty(key).GetString()!, CultureInfo.InvariantCulture);
}
