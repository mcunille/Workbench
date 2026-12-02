// Copyright (c) 2026 The White Stag Collection.

using Microsoft.Data.SqlClient;
using Workbench.Server.IntegrationTests.Infrastructure;
using Xunit;

namespace Workbench.Server.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class JournalSecurityTests(SqlServerFixture sqlServer)
{
    [Fact]
    public async Task RestrictedPrincipalCannotExecuteKernelOrMutateJournalTables()
    {
        // GIVEN a migrated database and the actual restricted web principal.
        await using var context = await JournalTestContext.OpenAsync(sqlServer);
        // WHEN SQL bypasses the typed source adapter.
        await using (var kernel = new SqlCommand("EXEC Accounting.PostJournal", context.Connection))
            Assert.Equal(229, (await Assert.ThrowsAsync<SqlException>(() => kernel.ExecuteNonQueryAsync())).Number);
        foreach (var periodKernel in new[] { "EnsureOpenPeriod", "ClosePeriod" })
        {
            await using var deniedKernel = new SqlCommand($"EXEC Accounting.[{periodKernel}]", context.Connection);
            Assert.Equal(229, (await Assert.ThrowsAsync<SqlException>(() => deniedKernel.ExecuteNonQueryAsync())).Number);
        }
        // THEN every durable journal table rejects each direct DML verb.
        foreach (var table in new[] { "PolicyFreezes", "SourceEvents", "JournalEntries", "JournalLines", "PostingReceipts",
            "Periods", "PeriodClosures", "PeriodCloseReceipts" })
            foreach (var statement in new[]
            {
            $"INSERT Accounting.[{table}] DEFAULT VALUES",
            $"UPDATE Accounting.[{table}] SET TenantId=TenantId",
            $"DELETE Accounting.[{table}]"
        })
            {
                await using var command = new SqlCommand(statement, context.Connection);
                Assert.Equal(229, (await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync())).Number);
            }
    }

    [Fact]
    public async Task CurrentAuthorityIsRequiredBeforeReceiptReplay()
    {
        // GIVEN a successful posting receipt owned by an authorized actor.
        await using var context = await JournalTestContext.OpenAsync(sqlServer);
        await context.CreateGeneralAccountsAsync();
        await context.ConfigureAsync();
        var source = await context.CreateSourceAsync();
        var request = Guid.NewGuid();
        await context.PostAsync(source, request);
        // WHEN the accounting role is revoked after the first response.
        await using (var admin = new SqlConnection(context.Application.AdminConnectionString))
        {
            await admin.OpenAsync();
            await using var revoke = new SqlCommand("""
                DELETE ur FROM [Identity].[UserRoles] ur JOIN Administration.AccountingRoles ar
                    ON ar.TenantId=ur.TenantId AND ar.RoleId=ur.RoleId
                    WHERE ur.TenantId=@tenant AND ur.UserId=@actor;
                """, admin);
            revoke.Parameters.AddWithValue("@tenant", JournalTestContext.TenantId);
            revoke.Parameters.AddWithValue("@actor", JournalTestContext.ActorId);
            await revoke.ExecuteNonQueryAsync();
        }
        // THEN even the original identical request cannot replay or append anything.
        Assert.Equal(50903, (await Assert.ThrowsAsync<SqlException>(() => context.PostAsync(source, request))).Number);
        Assert.Equal(1, await context.CountAsync("PostingReceipts"));
        Assert.Equal(1, await context.CountAsync("JournalEntries"));
    }

    [Fact]
    public async Task MissingSessionForeignSourceAndChangedRequestCannotCrossTheBoundary()
    {
        // GIVEN one tenant-scoped source and an authorized session.
        await using var context = await JournalTestContext.OpenAsync(sqlServer);
        await context.CreateGeneralAccountsAsync();
        await context.ConfigureAsync();
        var local = await context.CreateSourceAsync();
        var foreign = await context.CreateSourceAsync(tenantId: JournalTestContext.OtherTenantId);
        // WHEN the session is absent or source belongs to another tenant.
        Assert.Equal(50903, (await Assert.ThrowsAsync<SqlException>(() =>
            context.PostAsync(local, sessionId: Guid.NewGuid()))).Number);
        Assert.Equal(51009, (await Assert.ThrowsAsync<SqlException>(() => context.PostAsync(foreign))).Number);
        var request = Guid.NewGuid();
        await context.PostAsync(local, request);
        // THEN request ID reuse with different canonical input conflicts without appending.
        Assert.Equal(51009, (await Assert.ThrowsAsync<SqlException>(() =>
            context.PostAsync(local, request, reference: "different"))).Number);
        Assert.Equal(1, await context.CountAsync("JournalEntries"));
        await using var otherTenant = await context.OpenOtherTenantAsync();
        Assert.Equal(0, await context.CountAsync("JournalEntries", otherTenant));
        Assert.Equal(0, await context.CountAsync("PostingReceipts", otherTenant));
        Assert.Equal(0, await context.CountAsync("Periods", otherTenant));
    }
}
