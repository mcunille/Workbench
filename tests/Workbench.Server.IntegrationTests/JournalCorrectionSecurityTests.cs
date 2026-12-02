// Copyright (c) 2026 The White Stag Collection.

using Microsoft.Data.SqlClient;
using Workbench.Server.IntegrationTests.Infrastructure;
using Xunit;

namespace Workbench.Server.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class JournalCorrectionSecurityTests(SqlServerFixture sqlServer)
{
    [Fact]
    public async Task DifferentCurrentlyAuthorizedActorCannotReplayAnotherActorsCommand()
    {
        // GIVEN a complete correction receipt and a second currently authorized same-tenant actor.
        await using var controls = await JournalControlTestContext.OpenAsync(sqlServer);
        var journal = controls.Journal;
        var original = await journal.PostAsync(await journal.CreateSourceAsync("300"));
        var request = Guid.NewGuid();
        await controls.CorrectAsync(original.JournalId, new DateOnly(2026, 10, 1), "280", request);
        var session = Guid.NewGuid();
        await using var admin = new SqlConnection(journal.Application.AdminConnectionString);
        await admin.OpenAsync();
        await using var grant = new SqlCommand("""
            INSERT [Identity].[UserRoles](TenantId,UserId,RoleId)
              SELECT @tenant,@actor,RoleId FROM Administration.AccountingRoles WHERE TenantId=@tenant AND Kind='Administrator';
            INSERT [Identity].[Sessions](Id,TenantId,UserId,TokenHash,SecurityVersion,CreatedAtUtc,LastSeenAtUtc,IdleExpiresAtUtc,AbsoluteExpiresAtUtc)
              SELECT @session,@tenant,@actor,CRYPT_GEN_RANDOM(32),SecurityVersion,SYSUTCDATETIME(),SYSUTCDATETIME(),
                DATEADD(hour,1,SYSUTCDATETIME()),DATEADD(hour,2,SYSUTCDATETIME()) FROM [Identity].[Users] WHERE Id=@actor;
            """, admin);
        grant.Parameters.AddWithValue("@tenant", JournalTestContext.TenantId);
        grant.Parameters.AddWithValue("@actor", AuthTestApplication.MemberUserId);
        grant.Parameters.AddWithValue("@session", session);
        await grant.ExecuteNonQueryAsync();
        var before = await controls.HistorySnapshotAsync();
        // WHEN that actor supplies the identical request and canonical command.
        var rejected = await Assert.ThrowsAsync<SqlException>(() => controls.CorrectAsync(original.JournalId,
            new DateOnly(2026, 10, 1), "280", request, actorId: AuthTestApplication.MemberUserId, sessionId: session));
        // THEN receipt ownership conflicts instead of returning another actor's result.
        Assert.Equal(51009, rejected.Number);
        Assert.Equal(before, await controls.HistorySnapshotAsync());
    }

    [Fact]
    [Trait("Category", "MutationProbe")]
    public async Task KernelAuthorityAssertionDetectsPermissionCheckRemovalBeforeReplay()
    {
        // GIVEN a trusted command receipt and a subsequently revoked source permission.
        await using var controls = await JournalControlTestContext.OpenAsync(sqlServer);
        var journal = controls.Journal;
        var original = await journal.PostAsync(await journal.CreateSourceAsync("300"));
        var request = Guid.NewGuid();
        await CorrectionAssertions.KernelAsync(controls, original.JournalId, request: request, executeCoreDirectly: true);
        await CorrectionAssertions.AdminAsync(journal,
            "DELETE ur FROM [Identity].[UserRoles] ur JOIN Administration.AccountingRoles ar ON ar.TenantId=ur.TenantId AND ar.RoleId=ur.RoleId");
        async Task AssertDenied() => Assert.Equal(51003, (await Assert.ThrowsAsync<SqlException>(() =>
            CorrectionAssertions.KernelAsync(controls, original.JournalId, request: request, executeCoreDirectly: true))).Number);
        await AssertDenied();
        // WHEN the disposable core no longer checks its trusted source permission.
        // Direct core execution isolates this invariant from the wrapper's separate authority guard.
        var definition = await ReadKernelAsync(journal);
        var mutated = definition.Replace(
            "EXEC Accounting.RequirePermission @ActorId,@SessionId,@RequiredPermission;", "PRINT N'';", StringComparison.Ordinal);
        Assert.NotEqual(definition, mutated);
        try
        {
            await AlterKernelAsync(journal, mutated);
            var assertion = await Record.ExceptionAsync(AssertDenied);
            // THEN the same denial assertion fails because the mutant replays without core authority.
            Assert.IsAssignableFrom<Xunit.Sdk.XunitException>(assertion);
        }
        finally { await RestoreKernelAsync(journal, definition); }
        await AssertDenied();
    }

    [Fact]
    public async Task KernelAndDurableTablesDenyDirectRuntimeWritesAndOtherTenantSeesNoHistory()
    {
        // GIVEN a committed correction visible to its tenant through a real restricted connection.
        await using var controls = await JournalControlTestContext.OpenAsync(sqlServer);
        var original = await controls.Journal.PostAsync(await controls.Journal.CreateSourceAsync("300"));
        await controls.CorrectAsync(original.JournalId, new DateOnly(2026, 10, 1), "280");
        // WHEN runtime SQL attempts direct execution or writes rather than the trusted adapter.
        await using (var kernel = new SqlCommand("EXEC Accounting.CorrectJournal", controls.Journal.Connection))
            Assert.Equal(229, (await Assert.ThrowsAsync<SqlException>(() => kernel.ExecuteNonQueryAsync())).Number);
        foreach (var table in new[] { "CorrectionGroups", "CorrectionReceipts", "SyntheticSourceRevisions" })
            foreach (var sql in new[] { $"INSERT Accounting.{table} DEFAULT VALUES", $"UPDATE Accounting.{table} SET TenantId=TenantId", $"DELETE Accounting.{table}" })
            {
                await using var command = new SqlCommand(sql, controls.Journal.Connection);
                Assert.Equal(229, (await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync())).Number);
            }
        // THEN another tenant can neither read the result nor use the original identity.
        await using var other = await controls.Journal.OpenOtherTenantAsync();
        foreach (var table in new[] { "CorrectionGroups", "CorrectionReceipts", "SyntheticSourceRevisions" })
            Assert.Equal(0, await controls.Journal.CountAsync(table, other));
        var error = await Assert.ThrowsAsync<SqlException>(() => controls.CorrectAsync(
            original.JournalId, new DateOnly(2026, 10, 2), null, connection: other));
        Assert.Equal(51003, error.Number);
        Assert.DoesNotContain(original.JournalId.ToString(), error.Message, StringComparison.OrdinalIgnoreCase);
        // AND a currently authorized actor in that other tenant still cannot resolve this tenant's original.
        var otherSession = Guid.NewGuid();
        await using (var admin = new SqlConnection(controls.Journal.Application.AdminConnectionString))
        {
            await admin.OpenAsync();
            await using var grant = new SqlCommand("""
                INSERT [Identity].[UserRoles](TenantId,UserId,RoleId)
                  SELECT @tenant,@actor,RoleId FROM Administration.AccountingRoles WHERE TenantId=@tenant AND Kind='Administrator';
                INSERT [Identity].[Sessions](Id,TenantId,UserId,TokenHash,SecurityVersion,CreatedAtUtc,LastSeenAtUtc,IdleExpiresAtUtc,AbsoluteExpiresAtUtc)
                  SELECT @session,@tenant,@actor,CRYPT_GEN_RANDOM(32),SecurityVersion,SYSUTCDATETIME(),SYSUTCDATETIME(),
                    DATEADD(hour,1,SYSUTCDATETIME()),DATEADD(hour,2,SYSUTCDATETIME()) FROM [Identity].[Users] WHERE Id=@actor;
                """, admin);
            grant.Parameters.AddWithValue("@tenant", JournalTestContext.OtherTenantId);
            grant.Parameters.AddWithValue("@actor", AuthTestApplication.OtherTenantUserId);
            grant.Parameters.AddWithValue("@session", otherSession);
            await grant.ExecuteNonQueryAsync();
        }
        var unavailable = await Assert.ThrowsAsync<SqlException>(() => controls.CorrectAsync(
            original.JournalId, new DateOnly(2026, 10, 2), null, connection: other,
            actorId: AuthTestApplication.OtherTenantUserId, sessionId: otherSession));
        Assert.Equal(51004, unavailable.Number);
        Assert.DoesNotContain(original.JournalId.ToString(), unavailable.Message, StringComparison.OrdinalIgnoreCase);
        // AND even a privileged attempt to relink a group to a different tenant violates tenant-qualified foreign keys.
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => CorrectionAssertions.AdminAsync(controls.Journal,
            "UPDATE Accounting.CorrectionGroups SET TenantId='bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb'"))).Number);
    }

    [Fact]
    public async Task RevokedAuthorityRejectsEvenACommittedReceiptReplay()
    {
        // GIVEN a successful correction with an immutable complete receipt.
        await using var controls = await JournalControlTestContext.OpenAsync(sqlServer);
        var original = await controls.Journal.PostAsync(await controls.Journal.CreateSourceAsync("300"));
        var request = Guid.NewGuid();
        await controls.CorrectAsync(original.JournalId, new DateOnly(2026, 10, 1), "280", request);
        var before = await controls.HistorySnapshotAsync();
        // WHEN the actor's accounting-role authority is revoked.
        await CorrectionAssertions.AdminAsync(controls.Journal, "DELETE ur FROM [Identity].[UserRoles] ur JOIN Administration.AccountingRoles ar ON ar.TenantId=ur.TenantId AND ar.RoleId=ur.RoleId");
        // THEN the original request cannot replay and the complete history remains unchanged.
        Assert.Equal(51003, (await Assert.ThrowsAsync<SqlException>(() => controls.CorrectAsync(
            original.JournalId, new DateOnly(2026, 10, 1), "280", request))).Number);
        Assert.Equal(before, await controls.HistorySnapshotAsync());
    }

    private static async Task RestoreKernelAsync(JournalTestContext journal, string definition)
    {
        await AlterKernelAsync(journal, definition);
        // Normalize SQL's CREATE/ALTER declaration; all remaining definition bytes must match.
        Assert.Equal(NormalizeDeclaration(definition), NormalizeDeclaration(await ReadKernelAsync(journal)));

        static string NormalizeDeclaration(string sql)
        {
            const string declaration = "CREATE PROCEDURE Accounting.CorrectJournalCore";
            return sql.StartsWith(declaration, StringComparison.Ordinal)
                ? "ALTER PROCEDURE Accounting.CorrectJournalCore" + sql[declaration.Length..]
                : sql;
        }
    }

    private static async Task<string> ReadKernelAsync(JournalTestContext journal)
    {
        await using var admin = new SqlConnection(journal.Application.AdminConnectionString);
        await admin.OpenAsync();
        return (string)(await CorrectionAssertions.ScalarAsync(admin,
            "SELECT OBJECT_DEFINITION(OBJECT_ID(N'Accounting.CorrectJournalCore'))"))!;
    }

    private static async Task AlterKernelAsync(JournalTestContext journal, string definition)
    {
        await using var admin = new SqlConnection(journal.Application.AdminConnectionString);
        await admin.OpenAsync();
        await using var command = new SqlCommand(
            definition.Replace("CREATE PROCEDURE", "ALTER PROCEDURE", StringComparison.Ordinal), admin);
        await command.ExecuteNonQueryAsync();
    }
}
