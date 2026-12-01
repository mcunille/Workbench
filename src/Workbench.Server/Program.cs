// Copyright (c) 2026 The White Stag Collection.

using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Workbench.Server.ServiceAdministration;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using System.Security.Claims;
using Workbench.Server.Application;
using Workbench.Server.Administration;
using Workbench.Server.Accounting;
using Workbench.Server.Authorization;
using Workbench.Server.Contracts;
using Workbench.Server.Health;
using Workbench.Server.Http;
using Workbench.Server.Identity;
using Workbench.Server.Inventory;
using Workbench.Server.Gemology;
using Workbench.Server.Persistence;
using Workbench.Server.Purchasing;
using Workbench.Server.Security;
using Workbench.Server.Tenancy;
using Workbench.Server.Operations;
using Workbench.Server.Storage;
using DurableSessionOptions = Workbench.Server.Identity.SessionOptions;

if (args is ["--worker"] or ["--worker", "--once"] or ["--worker", "--drain"])
{
    await WorkerHost.RunAsync(args is ["--worker", "--once"], args is ["--worker", "--drain"]);
    return;
}

if (args is ["--health-check"])
{
    var configuredUrl = Environment.GetEnvironmentVariable("WORKBENCH_HEALTH_URL")
        ?? "http://127.0.0.1:8080/health/ready";

    if (!Uri.TryCreate(configuredUrl, UriKind.Absolute, out var readinessUri))
    {
        Environment.ExitCode = 1;
        return;
    }

    using var healthClient = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
    if (Environment.GetEnvironmentVariable("WORKBENCH_HEALTH_HOST") is { Length: > 0 } healthHost)
    {
        healthClient.DefaultRequestHeaders.Host = healthHost;
    }
    Environment.ExitCode = await HealthProbe.RunAsync(healthClient, readinessUri);
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders().AddProvider(new SafeTelemetryLoggerProvider(Console.Out));
var developmentSuffix = DevelopmentEnvironmentIdentity.GetSuffix(builder.Configuration, builder.Environment);
var configuredWebConnection =
    ProductionSecurityConfigurationValidator.GetWebConnectionString(builder.Configuration);
var configuredTenantContextProof = string.IsNullOrWhiteSpace(configuredWebConnection)
    ? null
    : TenantContextProof.Parse(
        ProductionSecurityConfigurationValidator.RequireTenantContextProofKey(builder.Configuration));
builder.Services.Configure<ForwardedHeadersOptions>(options =>
    PublicEndpointConfiguration.ConfigureProxy(builder.Configuration, options, required: false));
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddHealthChecks().AddCheck(
    "self",
    () => HealthCheckResult.Healthy(),
    tags: ["live"]);
if (!string.IsNullOrWhiteSpace(configuredWebConnection))
{
    builder.Services.AddHealthChecks().AddCheck(
        "database",
        new DatabaseReadinessCheck(configuredWebConnection, configuredTenantContextProof!),
        tags: ["ready"]);
}
else
{
    builder.Services.AddHealthChecks().AddCheck(
        "database",
        () => HealthCheckResult.Unhealthy("The Workbench database is not configured."),
        tags: ["ready"]);
}
builder.Services.AddSingleton<IReleaseInformation, AssemblyReleaseInformation>();
builder.Services.AddHostedService<ProductionSecurityConfigurationValidator>();
builder.Services.AddHostedService<OperationalConfigurationValidator>();
builder.Services.AddHealthChecks().AddCheck<BlobReadinessCheck>("blob", tags: ["ready"])
    .AddCheck<SmtpReadinessCheck>("smtp", tags: ["ready"]);
builder.Services.AddSingleton<IBlobStore>(services => OperationalConfiguration.CreateStore(
    services.GetRequiredService<IConfiguration>()) ?? throw new InvalidOperationException("Blob storage is not configured."));
builder.Services.AddScoped<AttachmentService>();
builder.Services.AddSingleton<PhotoProcessor>();
builder.Services.AddScoped<ItemPhotoService>();
builder.Services.AddSingleton<DocumentValidator>();
builder.Services.AddScoped<AcquisitionDocumentService>();
builder.Services.AddScoped<PurchaseOrderDocumentService>();
builder.Services.AddScoped<PurchaseOrderDocumentDisposalService>();
builder.Services.AddSingleton<ItemExportCapacity>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(new DurableSessionOptions());
builder.Services.AddSingleton(services => configuredTenantContextProof ?? TenantContextProof.Parse(
    ProductionSecurityConfigurationValidator.RequireTenantContextProofKey(
        services.GetRequiredService<IConfiguration>())));
builder.Services.AddSingleton<SessionService>(services => new SessionService(
    RequireWebConnectionString(services.GetRequiredService<IConfiguration>()),
    services.GetRequiredService<DurableSessionOptions>(),
    services.GetRequiredService<TenantContextProof>()));
builder.Services.AddScoped<IPasswordHasher<ServiceAdminAccount>, PasswordHasher<ServiceAdminAccount>>();
builder.Services.AddScoped<ServiceAdminSessionService>(services => new ServiceAdminSessionService(
    RequireWebConnectionString(services.GetRequiredService<IConfiguration>()),
    services.GetRequiredService<DurableSessionOptions>(),
    services.GetRequiredService<IPasswordHasher<ServiceAdminAccount>>()));
builder.Services.AddScoped<ServiceAdminAuthenticationEvents>();
builder.Services.AddScoped<GemReferenceEffectiveReadService>();
builder.Services.AddScoped<GemReferenceTenantService>();
builder.Services.AddScoped<GemReferenceDraftService>(services => new GemReferenceDraftService(
    RequireWebConnectionString(services.GetRequiredService<IConfiguration>())));
builder.Services.AddScoped<GemReferencePublicationService>(services => new GemReferencePublicationService(
    RequireWebConnectionString(services.GetRequiredService<IConfiguration>())));
builder.Services.AddScoped<GemReferenceAdminReadService>(services => new GemReferenceAdminReadService(
    RequireWebConnectionString(services.GetRequiredService<IConfiguration>())));
builder.Services.AddSingleton<DummyPasswordHash>();
builder.Services.AddScoped<IIdentityVerifier>(services => new BuiltInPasswordVerifier(
    RequireWebConnectionString(services.GetRequiredService<IConfiguration>()),
    services.GetRequiredService<IPasswordHasher<WorkbenchUser>>(),
    services.GetRequiredService<TenantContextProof>(),
    services.GetRequiredService<DummyPasswordHash>()));
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSingleton<DevelopmentIdentityMessageDelivery>();
    builder.Services.AddSingleton<IIdentityMessageDelivery>(services =>
        services.GetRequiredService<DevelopmentIdentityMessageDelivery>());
    builder.Services.AddSingleton<ISensitiveRequestRateLimiter, DevelopmentSensitiveRequestRateLimiter>();
}
else
{
    builder.Services.AddSingleton<IIdentityMessageDelivery, DisabledIdentityMessageDelivery>();
    if (string.IsNullOrWhiteSpace(configuredWebConnection))
    {
        builder.Services.AddSingleton<ISensitiveRequestRateLimiter, DisabledSensitiveRequestRateLimiter>();
    }
    else
    {
        builder.Services.AddSingleton<ISensitiveRequestRateLimiter>(services =>
            new SqlSensitiveRequestRateLimiter(configuredWebConnection, services.GetRequiredService<TenantContextProof>()));
    }
}
if (builder.Configuration["Identity:DeliveryProvider"] == "Smtp")
{
    builder.Services.AddSingleton<IIdentityMessageDelivery>(services => new SmtpIdentityMessageDelivery(
        OperationalConfiguration.ReadSmtp(services.GetRequiredService<IConfiguration>())));
}
if (builder.Configuration["Identity:DeliveryProvider"] == "Graph")
{
    builder.Services.AddSingleton<IIdentityMessageDelivery>(services => new QueuedGraphIdentityMessageDelivery(
        OperationalConfiguration.ReadGraph(services.GetRequiredService<IConfiguration>())));
}
builder.Services.AddScoped<IdentityOperationService>(services => new IdentityOperationService(
    RequireWebConnectionString(services.GetRequiredService<IConfiguration>()),
    services.GetRequiredService<IIdentityMessageDelivery>(),
    services.GetRequiredService<ISensitiveRequestRateLimiter>(),
    services.GetRequiredService<UserManager<WorkbenchUser>>(),
    services.GetRequiredService<TimeProvider>(),
    services.GetRequiredService<TenantContextProof>(),
    services.GetRequiredService<IDataProtectionProvider>(),
    services.GetRequiredService<IConfiguration>(),
    services.GetRequiredService<IHostEnvironment>(),
    services.GetRequiredService<IHttpContextAccessor>()));
builder.Services.AddScoped<SecurityAuditWriter>();
builder.Services
    .AddIdentityCore<WorkbenchUser>(options =>
    {
        WorkbenchPasswordPolicy.Configure(options.Password);
    })
    .AddRoles<WorkbenchRole>()
    .AddEntityFrameworkStores<WorkbenchDbContext>();
builder.Services.AddScoped<SessionAuthenticationEvents>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped(services =>
{
    var context = services.GetRequiredService<IHttpContextAccessor>().HttpContext;
    if (ServiceAdminCookieHandler.IsServiceAdminRequest(context))
        throw new InvalidOperationException("Tenant authority is unavailable on service-admin routes.");
    var principal = context?.User;
    return new TenantContext(ParseGuidClaim(principal, SessionCookieHandler.TenantIdClaimType));
});
builder.Services.AddScoped(services =>
{
    var context = services.GetRequiredService<IHttpContextAccessor>().HttpContext;
    if (ServiceAdminCookieHandler.IsServiceAdminRequest(context))
        throw new InvalidOperationException("Tenant authority is unavailable on service-admin routes.");
    var principal = context?.User;
    return new RequestActor(
        ParseRequiredGuidClaim(principal, ClaimTypes.NameIdentifier),
        ParseRequiredGuidClaim(principal, SessionCookieHandler.TenantIdClaimType),
        ParseRequiredGuidClaim(principal, SessionCookieHandler.SessionIdClaimType),
        principal?.FindAll(SessionCookieHandler.PermissionClaimType)
            .Select(claim => claim.Value)
            .ToHashSet(StringComparer.Ordinal) ?? []);
});
builder.Services.AddDbContext<WorkbenchDbContext>((services, options) =>
{
    options.UseSqlServer(RequireWebConnectionString(services.GetRequiredService<IConfiguration>()));
    options.AddInterceptors(
        new TenantConnectionInterceptor(
            services.GetRequiredService<TenantContext>(),
            services.GetRequiredService<TenantContextProof>()),
        new TenantSaveChangesInterceptor(services.GetRequiredService<TenantContext>()));
});

var dataProtection = builder.Services
    .AddDataProtection()
    .SetApplicationName("Workbench" + developmentSuffix);
if (!string.IsNullOrWhiteSpace(configuredWebConnection))
{
    builder.Services.AddDbContext<DataProtectionKeyDbContext>(options => options.UseSqlServer(configuredWebConnection));
    dataProtection.PersistKeysToDbContext<DataProtectionKeyDbContext>();
}
if (!builder.Environment.IsDevelopment())
{
    var certificatePath = ProductionSecurityConfigurationValidator.GetCertificatePath(builder.Configuration);
    if (!string.IsNullOrWhiteSpace(certificatePath))
    {
        DeploymentSecrets.ConfigureProtection(dataProtection, builder.Configuration);
    }
}

builder.Services
    .AddAuthentication("WorkbenchRoute")
    .AddPolicyScheme("WorkbenchRoute", "Route authority", options =>
        options.ForwardDefaultSelector = context => ServiceAdminCookieHandler.IsServiceAdminRequest(context)
            ? ServiceAdminCookieHandler.Scheme : SessionCookieHandler.Scheme)
    .AddCookie(ServiceAdminCookieHandler.Scheme, options =>
    {
        options.Cookie.Name = builder.Environment.IsDevelopment()
            ? ".Workbench.ServiceAdmin" + developmentSuffix : "__Host-Workbench.ServiceAdmin";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        options.Cookie.Path = "/";
        options.ExpireTimeSpan = TimeSpan.FromHours(12);
        options.SlidingExpiration = false;
        options.EventsType = typeof(ServiceAdminAuthenticationEvents);
        options.LoginPath = PathString.Empty;
        options.AccessDeniedPath = PathString.Empty;
    })
    .AddCookie(SessionCookieHandler.Scheme, options =>
    {
        options.Cookie.Name = builder.Environment.IsDevelopment()
            ? ".Workbench.Session" + developmentSuffix
            : "__Host-Workbench.Session";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        options.Cookie.Path = "/";
        options.ExpireTimeSpan = TimeSpan.FromHours(12);
        options.SlidingExpiration = false;
        options.EventsType = typeof(SessionAuthenticationEvents);
        options.LoginPath = PathString.Empty;
        options.AccessDeniedPath = PathString.Empty;
    });
builder.Services.AddAuthorization(options =>
{
    options.DefaultPolicy = new AuthorizationPolicyBuilder(SessionCookieHandler.Scheme).RequireAuthenticatedUser().Build();
    options.AddPolicy(ServiceAdminCookieHandler.Policy, policy =>
        policy.AddAuthenticationSchemes(ServiceAdminCookieHandler.Scheme).RequireAuthenticatedUser());
    foreach (var permission in new[]
    {
        WorkbenchPermissions.AccountingConfigurationRead, WorkbenchPermissions.AccountingConfigurationManage,
        WorkbenchPermissions.AccountingReportsRead, WorkbenchPermissions.AccountingReportsExport
    })
        options.AddPolicy(permission, policy => policy.AddAuthenticationSchemes(SessionCookieHandler.Scheme).RequireAuthenticatedUser().RequireClaim(SessionCookieHandler.PermissionClaimType, permission));
    options.AddPolicy(
        WorkbenchPermissions.TenantUsersManage,
        policy => policy.AddAuthenticationSchemes(SessionCookieHandler.Scheme).RequireAuthenticatedUser().RequireClaim(
            SessionCookieHandler.PermissionClaimType,
            WorkbenchPermissions.TenantUsersManage));
});
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = builder.Environment.IsDevelopment()
        ? ".Workbench.Antiforgery" + developmentSuffix
        : "__Host-Workbench.Antiforgery";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
    options.Cookie.Path = "/";
});
builder.Services.AddOpenApi("beta", options => options.AddDocumentTransformer((document, context, cancellationToken) =>
{
    document.Info.Version = "beta";
    document.Info.Description = "Unreleased beta API. Contracts are expected to change; the first release establishes v1. " +
        "The frontend and server ship together without revision negotiation. Endpoint validation and concurrency conflicts " +
        "govern requests; preserve unsaved changes before manually reloading a stale browser.";
    return Task.CompletedTask;
}));
builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
        context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier;
});

var app = builder.Build();

app.UseForwardedHeaders();
app.UseMiddleware<BrowserSecurityHeadersMiddleware>();
app.UseExceptionHandler();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRouting();
app.UseMiddleware<DraftOrderCacheMiddleware>();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<PhotoUploadLimitsMiddleware>();
app.UseMiddleware<DocumentUploadLimitsMiddleware>();
app.UseMiddleware<GemReferenceCurationLimitsMiddleware>();
app.UseMiddleware<WorkbenchAntiforgeryMiddleware>();
app.UseMiddleware<DraftOrderRequestMiddleware>();

app.MapGet(
        "/api/beta/system",
        (IReleaseInformation releaseInformation) =>
            new SystemResponse("Workbench", releaseInformation.Version))
    .WithName("GetSystem")
    .Produces<SystemResponse>();

app.MapWorkbenchAuthentication();
app.MapServiceAdminAuthentication();
app.MapWorkbenchInventory();
app.MapGemReference();
app.MapGemReferenceTenantWrites();
app.MapGemReferenceCuration();
app.MapPurchaseOrderDrafts();
app.MapPurchaseOrders();
app.MapSuppliers();
app.MapWorkbenchRecovery();
app.MapTenantUserAdministration();
app.MapAccountingRoleAdministration();
app.MapAccounting();
app.MapSupplierOpenItemReports();
app.MapJournalReports();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("live"),
    ResponseWriter = HealthResponseWriter.WriteAsync,
});

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration =>
        registration.Tags.Contains("live") || registration.Tags.Contains("ready"),
    ResponseWriter = HealthResponseWriter.WriteAsync,
});

app.Map("/api/beta/{**path}", () => Results.Problem(
    statusCode: StatusCodes.Status404NotFound,
    title: "API route not found.",
    type: "https://www.rfc-editor.org/rfc/rfc9110#section-15.5.5"));
app.Map("/api/{**path}", RetiredApiResponse.Unsupported).ExcludeFromDescription();

app.MapFallbackToFile("index.html");

app.Run();

static string RequireWebConnectionString(IConfiguration configuration) =>
    ProductionSecurityConfigurationValidator.GetWebConnectionString(configuration)
    ?? throw new InvalidOperationException("The Workbench web database connection is not configured.");

static Guid? ParseGuidClaim(ClaimsPrincipal? principal, string claimType) =>
    Guid.TryParse(principal?.FindFirst(claimType)?.Value, out var value) ? value : null;

static Guid ParseRequiredGuidClaim(ClaimsPrincipal? principal, string claimType) =>
    ParseGuidClaim(principal, claimType)
    ?? throw new InvalidOperationException("An authoritative request actor is required.");

public partial class Program;
