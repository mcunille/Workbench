// Copyright (c) 2026 The White Stag Collection.
using System.Data;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Workbench.Server.IntegrationTests.Infrastructure;
using Xunit;

namespace Workbench.Server.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class SupplierOpenItemAtomicityTests(SupplierAtomicityScenarios scenarios) : IClassFixture<SupplierAtomicityScenarios>
{
    [Theory]
    [InlineData(false, "Purchasing.SupplierControlAttributions")]
    [InlineData(true, "Purchasing.SupplierControlAttributions")]
    public async Task FailedPostingLeavesNoFinancialEvidence(bool application, string faultTable)
    {
        // GIVEN a real bill, with posted payment funding for application faults; receipt-stage faults have separate owners.
        await using var prepared = await scenarios.OpenAsync(application ? "payment150" : "bill150");
        var context = prepared.Context;
        var bill = Guid.Parse(prepared.Data["bill"]!.ToString());
        var command = application
            ? await context.Allocation.CommandAsync(Guid.Parse(prepared.Data["funding"]!.ToString()), bill)
            : await context.CommandAsync();
        if (!application) await context.AllocateAsync(command, bill, "100");
        var operation = application ? "ApplySupplierFunds" : "RecordSupplierPayment";
        var request = Guid.NewGuid();
        var faultTables = new[] { "Accounting.SourceEvents", "Accounting.JournalEntries", faultTable };
        // Install the probes before the first attempt so alternating stages leaves the command plan in place.
        for (var index = 0; index < faultTables.Length; index++)
        {
            var table = faultTables[index];
            var schema = table.Split('.')[0];
            await context.Bills.AdminAsync($"""
                CREATE TRIGGER {schema}.SupplierCommandFault{index} ON {table} AFTER INSERT AS
                IF CONVERT(int, SESSION_CONTEXT(N'workbench_test_supplier_fault')) = {index}
                    THROW {51995 + index}, 'Disposable supplier stage fault.', 1;
                """);
        }
        await using var selectFault = new SqlCommand("EXEC sys.sp_set_session_context N'workbench_test_supplier_fault', @stage",
            context.Bills.Journal.Connection);
        var stage = selectFault.Parameters.Add("@stage", SqlDbType.Int);
        var before = await SnapshotAsync(context);
        for (var index = 0; index < faultTables.Length; index++)
        {
            stage.Value = index;
            await selectFault.ExecuteNonQueryAsync();
            // WHEN the selected write fails THEN every financial row, item version, audit and receipt returns to its prior bytes.
            var error = await Assert.ThrowsAsync<SqlException>(() => context.Bills.ExecuteAsync(operation, request, command));
            Assert.Equal(51995 + index, error.Number);
            Assert.Equal(before, await SnapshotAsync(context));
        }
        // AND the identical request can commit once with no fault selected.
        stage.Value = DBNull.Value;
        await selectFault.ExecuteNonQueryAsync();
        await context.Bills.ExecuteAsync(operation, request, command);
        Assert.Equal(1, await context.Bills.ScalarAsync<int>($"SELECT COUNT(*) FROM Purchasing.SupplierFinancialReceipts WHERE RequestId='{request}'"));
        Assert.Equal(50m, await context.Allocation.BalanceAsync(bill));
    }

    internal static async Task<string> SnapshotAsync(SupplierPaymentTestContext context, bool includeSecurityAudit = true)
    {
        // Full persisted rows catch partial updates as well as leaked inserts; database rowversion counters are not transactional.
        var tables = new[] { "Accounting.SourceEvents", "Accounting.JournalEntries", "Accounting.JournalLines", "Accounting.PostingReceipts",
            "Accounting.PolicyFreezes", "Accounting.Periods", "Accounting.CorrectionGroups", "Accounting.CorrectionReceipts",
            "Purchasing.SupplierPayments", "Purchasing.SupplierPaymentVersions", "Purchasing.SupplierPaymentCorrections", "Purchasing.SupplierOpenItems", "Purchasing.SupplierItemVersions",
            "Purchasing.SupplierApplications", "Purchasing.SupplierItemMovements", "Purchasing.SupplierControlAttributions",
            "Purchasing.SupplierApplicationVersions", "Purchasing.SupplierApplicationReversals",
            "Purchasing.SupplierFinancialGroups", "Purchasing.SupplierFinancialReceipts", "Security.TenantSecurityAuditEvents" };
        var statements = tables.Where(table => includeSecurityAudit || table != "Security.TenantSecurityAuditEvents")
            .Select(table => $"SELECT COALESCE((SELECT * FROM {table} FOR JSON PATH,INCLUDE_NULL_VALUES),'[]');");
        await using var connection = new SqlConnection(context.Bills.Journal.Application.AdminConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(string.Join('\n', statements), connection);
        await using var reader = await command.ExecuteReaderAsync();
        var snapshots = new List<string>();
        do
        {
            Assert.True(await reader.ReadAsync());
            var rows = reader.GetString(0);
            snapshots.Add(string.Join('\n', JsonNode.Parse(rows)!.AsArray().Select(row => row!.ToJsonString()).Order(StringComparer.Ordinal)));
        } while (await reader.NextResultAsync());
        return string.Join('\n', snapshots);
    }
}
