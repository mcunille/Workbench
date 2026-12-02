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

internal sealed class WorkbenchAccounts(DbContextOptions<WorkbenchAccounts> options)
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
    }
}

internal sealed class WorkbenchAccountsFactory : IDesignTimeDbContextFactory<WorkbenchAccounts>
{
    public WorkbenchAccounts CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Workbench")
            ?? throw new InvalidOperationException("Set ConnectionStrings__Workbench to the database setup connection.");
        return new WorkbenchAccounts(new DbContextOptionsBuilder<WorkbenchAccounts>().UseSqlServer(connection).Options);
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
        var db = scope.ServiceProvider.GetRequiredService<WorkbenchAccounts>();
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
