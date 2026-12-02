using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.Data;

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
        var auth = app.MapGroup(AuthPrefix).WithTags("Authentication");
        auth.MapPost("/login", LoginAsync).WithName("Login")
            .Produces<AccessTokenResponse>().ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized);
        auth.MapIdentityApi<WorkbenchAccount>().Add(endpoint =>
        {
            if (endpoint is RouteEndpointBuilder { RoutePattern.RawText: AuthPrefix + "/refresh" })
            {
                return;
            }
            endpoint.Metadata.Add(new SuppressMatchingMetadata());
            endpoint.Metadata.Add(new ExcludeFromDescriptionAttribute());
        });
    }

    public static Guid TenantId(HttpContext http) => http.Features.Get<WorkbenchAccount>()!.TenantId;

    private static async Task<Results<EmptyHttpResult, ProblemHttpResult>> LoginAsync(
        LoginRequest request, SignInManager<WorkbenchAccount> signIn)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
        {
            return TypedResults.Problem(title: "Enter a username and password.", statusCode: StatusCodes.Status400BadRequest);
        }

        signIn.AuthenticationScheme = IdentityConstants.BearerScheme;
        var result = await signIn.PasswordSignInAsync(request.Email, request.Password, isPersistent: false, lockoutOnFailure: true);
        if (result.RequiresTwoFactor && request.TwoFactorCode is { Length: > 0 } code)
        {
            result = await signIn.TwoFactorAuthenticatorSignInAsync(code, isPersistent: false, rememberClient: false);
        }
        else if (result.RequiresTwoFactor && request.TwoFactorRecoveryCode is { Length: > 0 } recoveryCode)
        {
            result = await signIn.TwoFactorRecoveryCodeSignInAsync(recoveryCode);
        }
        return result.Succeeded
            ? TypedResults.Empty
            : TypedResults.Problem(detail: result.ToString(), statusCode: StatusCodes.Status401Unauthorized);
    }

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
