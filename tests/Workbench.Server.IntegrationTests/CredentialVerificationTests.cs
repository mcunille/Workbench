// Copyright (c) 2026 The White Stag Collection.

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Workbench.Server.Identity;
using Workbench.Server.IntegrationTests.Infrastructure;
using Workbench.Server.Persistence;
using Workbench.Server.Tenancy;
using Xunit;

namespace Workbench.Server.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class CredentialVerificationTests(SqlServerFixture sqlServer) : IAsyncLifetime
{
    private static readonly Guid TenantId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid PasswordlessUserId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private const string Email = "admin@example.com";
    private const string Password = "Correct-Horse-Battery-Staple-47!";
    private SqlTestDatabase _database = null!;
    private string _webConnectionString = null!;
    private TenantContextProof _contextProof = null!;

    public async Task InitializeAsync()
    {
        // GIVEN an isolated current schema before creating credentials and seeding local identities.
        _database = await sqlServer.CreateMigratedDatabaseAsync();
        _webConnectionString = await _database.CreateWebUserAsync();
        _contextProof = new TenantContextProof(await _database.GetTenantContextProofKeyAsync());
        await SeedUsersAsync();
    }

    public Task DisposeAsync() => _database.DisposeAsync().AsTask();

    [Theory]
    [InlineData(Email, "wrong-password")]
    public async Task InvalidCredentialsReturnOneIndistinguishableFailure(string email, string password)
    {
        var verifier = CreateVerifier();

        var identity = await verifier.VerifyAsync(email, password, CancellationToken.None);

        Assert.Null(identity);
    }

    [Fact]
    public async Task EnabledPasswordlessAccountCannotAuthenticateWithTheDummyCredential()
    {
        var verifier = CreateVerifier();

        var identity = await verifier.VerifyAsync(
            "invited@example.com",
            "dummy-password-never-accepted",
            CancellationToken.None);

        Assert.Null(identity);
    }

    private BuiltInPasswordVerifier CreateVerifier() =>
        new(_webConnectionString, new PasswordHasher<WorkbenchUser>(), _contextProof, new DummyPasswordHash());

    private async Task SeedUsersAsync()
    {
        var options = new DbContextOptionsBuilder<WorkbenchDbContext>()
            .UseSqlServer(_database.AdminConnectionString)
            .Options;
        await using var database = new WorkbenchDbContext(options, TenantContext.None);

        database.Tenants.Add(new Tenant
        {
            Id = TenantId,
            Name = "Tenant A",
            NormalizedName = "TENANT A",
            CreatedAtUtc = DateTimeOffset.UtcNow,
        });
        var user = CreateUser(UserId, Email);
        user.PasswordHash = new PasswordHasher<WorkbenchUser>().HashPassword(user, Password);
        var passwordlessUser = CreateUser(PasswordlessUserId, "invited@example.com");
        database.Users.AddRange(user, passwordlessUser);
        database.LoginDirectory.AddRange(
            CreateDirectoryEntry(user),
            CreateDirectoryEntry(passwordlessUser));

        await database.SaveChangesAsync();
    }

    private static WorkbenchUser CreateUser(Guid userId, string email) =>
        new()
        {
            Id = userId,
            TenantId = TenantId,
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            EmailConfirmed = true,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            State = AccountState.Enabled,
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };

    private static LoginDirectoryEntry CreateDirectoryEntry(WorkbenchUser user) =>
        new()
        {
            NormalizedEmail = user.NormalizedEmail!,
            UserId = user.Id,
            TenantId = user.TenantId,
        };
}
