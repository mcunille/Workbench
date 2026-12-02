// Copyright (c) 2026 The White Stag Collection.
using System.Data;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Workbench.Server.Accounting;
using Workbench.Server.IntegrationTests.Infrastructure;
using Xunit;
using static Workbench.Server.IntegrationTests.AcquisitionEndpointTests;

namespace Workbench.Server.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class AccountingReadbackTests(SqlServerFixture sqlServer, AccountingReadbackScenarios scenarios)
    : IClassFixture<AccountingReadbackScenarios>
{
    private const string Route = "/api/beta/accounting/readback";

    [Fact]
    public async Task ExportTiesTrialBalanceAndSupplierEvidenceToOneHistoricalCutoff()
    {
        await using var prepared = await scenarios.OpenAsync("readback");
        var history = prepared.Context;
        var advance = Guid.Parse(prepared.Data["funding"]!.GetValue<string>());
        var bill = Guid.Parse(prepared.Data["bill"]!.GetValue<string>());
        var before = await history.Bills.ScalarAsync<DateTimeOffset>("SELECT SYSDATETIMEOFFSET()");
        var app = history.Bills.Journal.Application;
        using var client = app.CreateClient();
        await LoginAsync(client, AuthTestApplication.AdminEmail);

        const string cutoff = "?postingThrough=2026-09-16";
        var command = await history.Allocation.CommandAsync(advance, bill);
        var journal = history.Bills.Journal;
        await using var writer = await journal.OpenSiblingAsync();
        await using var transaction = (SqlTransaction)await writer.BeginTransactionAsync();
        await using (var apply = new SqlCommand("Purchasing.ApplySupplierFunds", writer, transaction) { CommandType = CommandType.StoredProcedure })
        {
            apply.Parameters.AddWithValue("@ActorId", JournalTestContext.ActorId);
            apply.Parameters.AddWithValue("@SessionId", journal.SessionId);
            apply.Parameters.AddWithValue("@RequestId", Guid.NewGuid());
            apply.Parameters.AddWithValue("@Command", command.ToJsonString());
            await apply.ExecuteScalarAsync();
        }
        var pendingDownload = Download(client, cutoff);
        try
        {
            await JournalReportEndpointTests.WaitForSqlStateAsync(async () => await history.Bills.ScalarAsync<int>("""
                SELECT COUNT(*) FROM sys.dm_tran_locks
                WHERE resource_database_id=DB_ID() AND resource_type='APPLICATION' AND request_status='WAIT';
                """) > 0);
            Assert.False(pendingDownload.IsCompleted);
        }
        finally
        {
            await transaction.CommitAsync();
        }
        var later = await pendingDownload;
        var earlier = await Download(client, cutoff + "&recordedThrough=" + Uri.EscapeDataString(before.ToUniversalTime().ToString("O")));
        Assert.Equal(before, earlier.RecordedThrough);
        Assert.Equal(new DateOnly(2026, 9, 16), later.PostingThrough);
        Assert.Equal(("100.00", "150.00"), (earlier.SupplierReconciliation.Totals.Advance, earlier.SupplierReconciliation.Totals.Payable));
        Assert.Equal(("0.00", "50.00"), (later.SupplierReconciliation.Totals.Advance, later.SupplierReconciliation.Totals.Payable));
        Assert.Equal(new ReportTotals("250.00", "250.00"), earlier.LedgerTotals);
        Assert.Equal(new ReportTotals("350.00", "350.00"), later.LedgerTotals);

        var allocation = later.AccountJournal.Except(earlier.AccountJournal).ToArray();
        Assert.Equal(2, allocation.Length);
        Assert.All(allocation, line =>
        {
            Assert.NotEqual(Guid.Empty, line.SourceId);
            Assert.NotEqual(Guid.Empty, line.SourceRevisionId);
            Assert.Equal(new DateOnly(2026, 9, 16), line.PostingDate);
            Assert.True(line.RecordedAtUtc > earlier.RecordedThrough);
        });

        foreach (var export in new[] { earlier, later })
        {
            Assert.True(export.SupplierReconciliation.IsComplete);
            Assert.All(export.TrialBalance, account =>
            {
                var lines = export.AccountJournal.Where(line => line.AccountId == account.AccountId);
                Assert.Equal(Amount(account.DebitActivity), lines.Sum(line => Amount(line.Debit)));
                Assert.Equal(Amount(account.CreditActivity), lines.Sum(line => Amount(line.Credit)));
            });
            Assert.All(export.SupplierReconciliation.Attributions, attribution =>
            {
                var line = Assert.Single(export.AccountJournal, l => l.JournalId == attribution.JournalId && l.Ordinal == attribution.JournalOrdinal);
                var movement = Assert.Single(export.SupplierReconciliation.Movements, m => m.Id == attribution.MovementId);
                Assert.Equal(line.SourceEventId, movement.SourceEventId);
                Assert.Equal(line.AccountId, attribution.AccountId);
            });
            Assert.All(export.SupplierReconciliation.Controls, control => Assert.Equal(control.JournalAmount, control.SubledgerAmount));
        }

        await history.Bills.AdminAsync("DELETE FROM Purchasing.SupplierControlAttributions;");
        var incomplete = await Download(client, cutoff);
        Assert.Equal(later.LedgerTotals, incomplete.LedgerTotals);
        Assert.False(incomplete.SupplierReconciliation.IsComplete);
        Assert.True(incomplete.SupplierReconciliation.UnresolvedTenantControlCount > 0);
    }

    [Fact]
    public async Task CorrectionAppearsAsOneLinkedGroupOnlyWithinBothCutoffs()
    {
        await using var controls = await JournalControlTestContext.OpenAsync(sqlServer);
        var journal = controls.Journal;
        var original = await journal.PostAsync(await journal.CreateSourceAsync("300"));
        using var client = journal.Application.CreateClient();
        await LoginAsync(client, AuthTestApplication.AdminEmail);
        var before = (await Download(client)).RecordedThrough;
        var correction = await controls.CorrectAsync(original.JournalId, new DateOnly(2026, 10, 1), "280");

        var asRecorded = await Download(client, "?recordedThrough=" + Uri.EscapeDataString(before.ToString("O")));
        var earlierPeriod = await Download(client, "?postingThrough=2026-09-30");
        foreach (var export in new[] { asRecorded, earlierPeriod })
        {
            Assert.Empty(export.Corrections);
            Assert.All(export.AccountJournal, line => Assert.Equal(original.JournalId, line.JournalId));
            Assert.Equal("300.00", Assert.Single(export.TrialBalance, row => row.AccountId == journal.DebitAccountId).DebitMinusCredit);
        }

        var updated = await Download(client, "?postingThrough=2026-10-01");
        var link = Assert.Single(updated.Corrections);
        Assert.Equal((original.JournalId, correction.ReversalJournalId, correction.ReplacementJournalId),
            (link.OriginalJournalId, link.ReversalJournalId, link.ReplacementJournalId));
        Assert.Equal("280.00", Assert.Single(updated.TrialBalance, row => row.AccountId == journal.DebitAccountId).DebitMinusCredit);
        Assert.Contains(updated.AccountJournal, line => line.JournalId == link.ReversalJournalId && line.RecordedAtUtc == link.RecordedAtUtc);
        Assert.Contains(updated.AccountJournal, line => line.JournalId == link.ReplacementJournalId && line.RecordedAtUtc == link.RecordedAtUtc);
    }

    [Fact]
    public async Task AttachmentUsesCurrentReportAuthorityAndTheRequestTenant()
    {
        await using var journal = await JournalTestContext.OpenAsync(sqlServer);
        await journal.CreateGeneralAccountsAsync();
        await journal.ConfigureAsync();
        await journal.PostAsync(await journal.CreateSourceAsync());
        var app = journal.Application;
        using var client = app.CreateClient();
        await LoginAsync(client, "member@example.com");
        using var denied = await client.GetAsync(Route);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        await using var db = new SqlConnection(app.AdminConnectionString);
        await db.OpenAsync();
        await using var grant = new SqlCommand("""
            INSERT [Identity].[UserRoles](TenantId,UserId,RoleId)
                SELECT @tenant,@member,RoleId FROM Administration.AccountingRoles
                WHERE TenantId=@tenant AND Kind='Reader'
            UNION ALL
                SELECT @otherTenant,@otherUser,RoleId FROM Administration.AccountingRoles
                WHERE TenantId=@otherTenant AND Kind='Reader';
            """, db);
        grant.Parameters.AddWithValue("@tenant", JournalTestContext.TenantId);
        grant.Parameters.AddWithValue("@member", AuthTestApplication.MemberUserId);
        grant.Parameters.AddWithValue("@otherTenant", JournalTestContext.OtherTenantId);
        grant.Parameters.AddWithValue("@otherUser", AuthTestApplication.OtherTenantUserId);
        await grant.ExecuteNonQueryAsync();

        using var reader = app.CreateClient();
        await LoginAsync(reader, "member@example.com");
        Assert.NotEmpty((await Download(reader)).AccountJournal);
        using var other = app.CreateClient();
        await LoginAsync(other, "other@example.com");
        var otherExport = await Download(other);
        Assert.Empty(otherExport.AccountJournal);
        Assert.Empty(otherExport.SupplierReconciliation.Items);
        Assert.Null(otherExport.Currency);
        using var invalid = await reader.GetAsync(Route + "?pageSize=1");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    private static decimal Amount(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);

    private static async Task<AccountingReadback> Download(HttpClient client, string query = "")
    {
        using var response = await client.GetAsync(Route + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("accounting-readback.json", response.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.True(response.Headers.CacheControl?.Private);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return Assert.IsType<AccountingReadback>(await response.Content.ReadFromJsonAsync<AccountingReadback>());
    }
}
