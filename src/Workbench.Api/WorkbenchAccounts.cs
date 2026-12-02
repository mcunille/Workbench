using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Options;

namespace Workbench.Api;

internal sealed class WorkbenchAccount : IdentityUser<Guid>
{
    public Guid TenantId { get; set; }
    public bool Enabled { get; set; }
}

internal sealed class WorkbenchDbContext(DbContextOptions<WorkbenchDbContext> options)
    : IdentityUserContext<WorkbenchAccount, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.HasDefaultSchema("auth");
        model.Entity<IdentityUserLogin<Guid>>().Property(login => login.LoginProvider).HasMaxLength(128);
        model.Entity<IdentityUserLogin<Guid>>().Property(login => login.ProviderKey).HasMaxLength(128);
        model.Entity<IdentityUserToken<Guid>>().Property(token => token.LoginProvider).HasMaxLength(128);
        model.Entity<IdentityUserToken<Guid>>().Property(token => token.Name).HasMaxLength(128);

        model.Entity<SupplierRow>(supplier =>
        {
            supplier.ToTable("Suppliers", "dbo", table =>
            {
                table.HasCheckConstraint("CK_Suppliers_Name", "LEN([Name]) > 0");
                table.HasCheckConstraint("CK_Suppliers_SocialLinks", "ISJSON([SocialLinks], ARRAY) = 1");
            });
            supplier.HasKey(row => new { row.TenantId, row.Id });
            supplier.Property(row => row.Name).HasMaxLength(200).UseCollation("Latin1_General_100_BIN2");
            supplier.Property(row => row.ContactName).HasMaxLength(200);
            supplier.Property(row => row.Email).HasMaxLength(320);
            supplier.Property(row => row.Phone).HasMaxLength(100);
            supplier.Property(row => row.Address).HasMaxLength(2000);
            supplier.Property(row => row.Website).HasMaxLength(2048);
            supplier.Property(row => row.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()", "DF_Suppliers_Created");
            supplier.Property(row => row.UpdatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()", "DF_Suppliers_Updated");
            supplier.HasIndex(row => new { row.TenantId, row.Name })
                .IsUnique().HasFilter("[ArchivedAtUtc] IS NULL").HasDatabaseName("UX_Suppliers_ActiveName");
        });
    }

    private sealed class SupplierRow
    {
        public Guid TenantId { get; set; }
        public Guid Id { get; set; }
        public required string Name { get; set; }
        public string? ContactName { get; set; }
        public string? Email { get; set; }
        public string? Phone { get; set; }
        public string? Address { get; set; }
        public string? Notes { get; set; }
        public string? Website { get; set; }
        public required string SocialLinks { get; set; }
        public DateTimeOffset CreatedAtUtc { get; set; }
        public DateTimeOffset UpdatedAtUtc { get; set; }
        public DateTimeOffset? ArchivedAtUtc { get; set; }
    }
}

internal sealed class WorkbenchDbContextFactory : IDesignTimeDbContextFactory<WorkbenchDbContext>
{
    public WorkbenchDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Workbench")
            ?? throw new InvalidOperationException("Set ConnectionStrings__Workbench to the database setup connection.");
        return new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>().UseSqlServer(connection).Options);
    }
}

internal sealed class WorkbenchSignInManager(
    UserManager<WorkbenchAccount> users,
    IHttpContextAccessor context,
    IUserClaimsPrincipalFactory<WorkbenchAccount> claims,
    IOptions<IdentityOptions> options,
    ILogger<SignInManager<WorkbenchAccount>> logger,
    IAuthenticationSchemeProvider schemes,
    IUserConfirmation<WorkbenchAccount> confirmation)
    : SignInManager<WorkbenchAccount>(users, context, claims, options, logger, schemes, confirmation)
{
    public override async Task<bool> CanSignInAsync(WorkbenchAccount user) =>
        user.Enabled && user.TenantId != Guid.Empty && await base.CanSignInAsync(user);

    public override async Task<bool> ValidateSecurityStampAsync(WorkbenchAccount? user, string? securityStamp) =>
        user is { Enabled: true, TenantId: var tenantId } && tenantId != Guid.Empty &&
        await base.ValidateSecurityStampAsync(user, securityStamp);
}

internal static class AccountProvisioning
{
    public static async Task ProvisionAsync(IServiceProvider services, IConfiguration configuration)
    {
        if (!Guid.TryParse(configuration["Provisioning:TenantId"], out var tenantId) || tenantId == Guid.Empty)
        {
            throw new InvalidOperationException("Set Provisioning__TenantId to the tenant's UUID.");
        }

        var admin = configuration["Provisioning:AdminPassword"];
        var agent = configuration["Provisioning:AgentPassword"];
        if (string.IsNullOrEmpty(admin) || string.IsNullOrEmpty(agent) || admin == agent)
        {
            throw new InvalidOperationException("Supply distinct provisioning passwords for admin and agent.");
        }

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkbenchDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<WorkbenchAccount>>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (await users.Users.AnyAsync())
        {
            throw new InvalidOperationException("Provisioning requires an empty Workbench account store.");
        }

        foreach (var (name, password) in new[] { ("admin", admin), ("agent", agent) })
        {
            var result = await users.CreateAsync(new WorkbenchAccount
            {
                Id = Guid.NewGuid(),
                UserName = name,
                Enabled = true,
                TenantId = tenantId,
            }, password);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException($"Could not provision {name}: {string.Join(" ", result.Errors.Select(error => error.Description))}");
            }
        }

        await transaction.CommitAsync();
    }
}
