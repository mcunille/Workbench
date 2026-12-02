using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;

namespace Workbench.Api;

internal static class WorkbenchAuthentication
{
    public const string TenantPolicy = "CurrentTenantAccount";
    private const string AuthPrefix = "/api/auth";

    public static void AddWorkbenchAuthentication(this WebApplicationBuilder builder, bool provisioning)
    {
        builder.Services.AddIdentityApiEndpoints<WorkbenchAccount>(options =>
        {
            options.Password.RequiredLength = 16;
        })
            .AddEntityFrameworkStores<WorkbenchDbContext>()
            .AddSignInManager<WorkbenchSignInManager>();
        builder.Services.AddAuthentication(IdentityConstants.BearerScheme);
        builder.Services.Configure<BearerTokenOptions>(IdentityConstants.BearerScheme, options =>
        {
            options.BearerTokenExpiration = TimeSpan.FromMinutes(15);
            options.RefreshTokenExpiration = TimeSpan.FromDays(1);
        });
        builder.Services.AddAuthorizationBuilder().AddPolicy(TenantPolicy, policy =>
            policy.AddAuthenticationSchemes(IdentityConstants.BearerScheme)
                .RequireAuthenticatedUser()
                .RequireAssertion(ResolveTenantAsync));

        if (!provisioning)
        {
            var protection = builder.Services.AddDataProtection().SetApplicationName("Workbench")
                .PersistKeysToDbContext<WorkbenchDbContext>();
            ConfigureCertificate(protection, builder.Configuration.GetSection("DataProtection"), builder.Environment.IsDevelopment());
        }
    }

    public static void MapWorkbenchAuthentication(this WebApplication app)
    {
        app.MapGroup(AuthPrefix).WithTags("Authentication").MapIdentityApi<WorkbenchAccount>().Add(endpoint =>
        {
            if (endpoint is RouteEndpointBuilder { RoutePattern.RawText: AuthPrefix + "/login" or AuthPrefix + "/refresh" })
            {
                return;
            }
            endpoint.Metadata.Add(new SuppressMatchingMetadata());
            endpoint.Metadata.Add(new ExcludeFromDescriptionAttribute());
        });
    }

    public static Guid TenantId(HttpContext http) => http.Features.Get<WorkbenchAccount>()!.TenantId;

    private static async Task<bool> ResolveTenantAsync(AuthorizationHandlerContext context)
    {
        if (context.Resource is not HttpContext http || context.User.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        var signIn = http.RequestServices.GetRequiredService<SignInManager<WorkbenchAccount>>();
        var account = await signIn.ValidateSecurityStampAsync(context.User);
        if (account is null)
        {
            return false;
        }

        http.Features.Set(account);
        return true;
    }

    private static void ConfigureCertificate(IDataProtectionBuilder protection, IConfigurationSection settings, bool development)
    {
        if (settings["CertificatePath"] is not { Length: > 0 } path)
        {
            if (development)
            {
                return;
            }
            throw new InvalidOperationException("Configure DataProtection:CertificatePath for the shared token keys.");
        }

        protection.ProtectKeysWithCertificate(LoadCertificate(path, settings["CertificateFormat"], settings["CertificatePasswordFile"]));
        protection.UnprotectKeysWithAnyCertificate(settings.GetSection("PreviousCertificates").GetChildren()
            .Select(previous => LoadCertificate(previous["Path"]!, previous["Format"], previous["PasswordFile"]))
            .ToArray());
    }

    private static X509Certificate2 LoadCertificate(string path, string? format, string? passwordFile)
    {
        var password = passwordFile is null ? null : File.ReadAllText(passwordFile).TrimEnd('\r', '\n');
        var bytes = string.Equals(format, "Base64", StringComparison.OrdinalIgnoreCase)
            ? Convert.FromBase64String(File.ReadAllText(path))
            : File.ReadAllBytes(path);
        return X509CertificateLoader.LoadPkcs12(bytes, password, X509KeyStorageFlags.EphemeralKeySet);
    }
}
