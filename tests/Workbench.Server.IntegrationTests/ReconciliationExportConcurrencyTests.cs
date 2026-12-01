// Copyright (c) 2026 The White Stag Collection.
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Workbench.Server.Accounting;
using Workbench.Server.IntegrationTests.Infrastructure;
using Workbench.Server.Persistence;
using Workbench.Server.Tenancy;
using Xunit;
using static Workbench.Server.IntegrationTests.ReconciliationExportTests;

namespace Workbench.Server.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class ReconciliationExportConcurrencyTests(ReconciliationExportRaceScenarios scenarios)
    : IClassFixture<ReconciliationExportRaceScenarios>
{
    [Fact]
    public async Task CaptureWaitsForASupplierPostingAndIncludesItsJournalAndMovementsTogether()
    {
        // GIVEN a real supplier posting completed inside a transaction whose commit is still held.
        await using var scenario = await scenarios.OpenAsync("exportCutoffs");
        var context = scenario.Context;
        var journal = context.Allocation.Journal;
        var command = await context.CommandAsync("25");
        await using var reader = await journal.OpenSiblingAsync();
        await using var nextReader = await journal.OpenSiblingAsync();
        var options = new DbContextOptionsBuilder<WorkbenchDbContext>().UseSqlServer(reader).Options;
        await using var db = new WorkbenchDbContext(options, new TenantContext(JournalTestContext.TenantId));
        var nextOptions = new DbContextOptionsBuilder<WorkbenchDbContext>().UseSqlServer(nextReader).Options;
        await using var nextDb = new WorkbenchDbContext(nextOptions, new TenantContext(JournalTestContext.TenantId));
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        using var file = new MemoryStream();
        var http = new DefaultHttpContext { RequestServices = services };
        http.Response.Body = file;
        var protection = new EphemeralDataProtectionProvider();
        var json = Options.Create(new JsonOptions());
        Task<IResult> Capture(WorkbenchDbContext database, CancellationToken token) =>
            ReconciliationExport.Read(http, null, null, database, protection, json, token);

        await using var admin = new SqlConnection(journal.Application.AdminConnectionString);
        await admin.OpenAsync();
        await using var probe = new SqlCommand("""
            SELECT COUNT(*) FROM sys.dm_tran_locks waiting
            JOIN sys.dm_tran_locks held ON held.resource_type=waiting.resource_type
                AND held.resource_database_id=waiting.resource_database_id
                AND held.resource_description=waiting.resource_description
                AND held.resource_associated_entity_id=waiting.resource_associated_entity_id
            WHERE waiting.resource_database_id=DB_ID() AND waiting.resource_type='APPLICATION'
                AND waiting.request_session_id=@reader AND waiting.request_status='WAIT'
                AND held.request_session_id=@writer AND held.request_status='GRANT'
            """, admin);
        probe.Parameters.AddWithValue("@writer", journal.Connection.ServerProcessId);
        probe.Parameters.AddWithValue("@reader", reader.ServerProcessId);
        async Task<bool> ExportIsWaiting() => (int)(await probe.ExecuteScalarAsync())! > 0;
        async Task Finish(string sql)
        {
            await using var transaction = new SqlCommand(sql, journal.Connection);
            await transaction.ExecuteNonQueryAsync();
        }

        await Finish("BEGIN TRANSACTION");
        Task<IResult> download;
        try
        {
            await context.RecordAsync(command);
            await using var held = new SqlCommand("""
                SELECT APPLOCK_MODE('public',N'Accounting:'+CONVERT(nvarchar(36),@tenant),'Transaction')
                """, journal.Connection);
            held.Parameters.AddWithValue("@tenant", JournalTestContext.TenantId);
            Assert.Equal("Exclusive", (string?)await held.ExecuteScalarAsync());

            // WHEN a held export is canceled THEN its SQL lock request is removed.
            using var cancel = new CancellationTokenSource();
            var canceled = Capture(db, cancel.Token);
            await JournalReportEndpointTests.WaitForSqlStateAsync(ExportIsWaiting);
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled);
            await JournalReportEndpointTests.WaitForSqlStateAsync(async () => !await ExportIsWaiting());

            // WHEN a fresh export reaches the same lock THEN release the already finished writer.
            probe.Parameters["@reader"].Value = nextReader.ServerProcessId;
            download = Capture(nextDb, CancellationToken.None);
            await JournalReportEndpointTests.WaitForSqlStateAsync(ExportIsWaiting);
            Assert.False(download.IsCompleted);
            await Finish("COMMIT TRANSACTION");
        }
        finally
        {
            await Finish("IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION");
        }

        // THEN the committed payment appears across the whole attachment.
        await (await download).ExecuteAsync(http);
        Assert.Equal(StatusCodes.Status200OK, http.Response.StatusCode);
        Assert.Contains("attachment", http.Response.Headers.ContentDisposition.ToString());
        file.Position = 0;
        using var after = await JsonDocument.ParseAsync(file);
        Assert.Equal((25m, 50m), Reconstruct(after.RootElement));
    }

    [Fact]
    public async Task AttachmentWritingStopsWhenTheRequestIsCanceled()
    {
        // GIVEN an attachment prepared from SQL and a response write that loses its client.
        await using var scenario = await scenarios.OpenAsync("exportCutoffs");
        await using var connection = await scenario.Context.Allocation.Journal.OpenSiblingAsync();
        var options = new DbContextOptionsBuilder<WorkbenchDbContext>().UseSqlServer(connection).Options;
        await using var db = new WorkbenchDbContext(options, new TenantContext(JournalTestContext.TenantId));
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        using var cancellation = new CancellationTokenSource();
        using var response = new CancelOnWriteStream(cancellation);
        var http = new DefaultHttpContext { RequestServices = services, RequestAborted = cancellation.Token };
        http.Response.Body = response;
        var result = await ReconciliationExport.Read(http, null, null, db, new EphemeralDataProtectionProvider(),
            Options.Create(new JsonOptions()), http.RequestAborted);

        // WHEN the result writes THEN cancellation interrupts encoding without finishing the attachment.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result.ExecuteAsync(http));
        Assert.True(cancellation.IsCancellationRequested);
        Assert.Contains("attachment", http.Response.Headers.ContentDisposition.ToString());
        Assert.Equal(0, response.Length);
    }

    private sealed class CancelOnWriteStream(CancellationTokenSource cancellation) : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellation.Cancel();
            return base.WriteAsync(buffer, cancellationToken);
        }
    }
}
