using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.OpenApi;
using Workbench.Api;

var builder = WebApplication.CreateBuilder(args);
var provisioning = args is ["--provision-accounts"];
var connectionString = builder.Configuration.GetConnectionString("Workbench")
    ?? throw new InvalidOperationException("ConnectionStrings:Workbench is required.");

builder.Services.AddSingleton(new SupplierStore(connectionString));
builder.Services.AddDbContext<WorkbenchDbContext>(options => options.UseSqlServer(connectionString));
builder.AddWorkbenchAuthentication(provisioning);
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks().AddCheck<SupplierDatabaseHealth>("suppliers", tags: ["ready"]);
builder.Services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
{
    document.Components ??= new OpenApiComponents();
    document.Components.SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme>
    {
        ["IdentityToken"] = new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer" },
    };
    foreach (var path in document.Paths.Where(path => path.Key.StartsWith("/api/suppliers", StringComparison.Ordinal)))
    {
        foreach (var operation in path.Value.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>())
        {
            operation.Security = [new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference("IdentityToken", document)] = [],
            }];
        }
    }
    return Task.CompletedTask;
}));

await using var app = builder.Build();
if (provisioning)
{
    await AccountProvisioning.ProvisionAsync(app.Services, app.Configuration);
    Console.WriteLine("Provisioned admin and agent accounts.");
    return;
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();
app.MapOpenApi().AllowAnonymous();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });
app.MapWorkbenchAuthentication();
app.MapSuppliers();
await app.RunAsync();

namespace Workbench.Api
{
    internal sealed class SupplierDatabaseHealth(SupplierStore suppliers, WorkbenchDbContext accounts) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken)
        {
            await suppliers.CheckConnectionAsync(cancellationToken);
            await accounts.DataProtectionKeys.AnyAsync(cancellationToken);
            return await accounts.Users.AnyAsync(account => account.Enabled, cancellationToken)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("Provision the Workbench accounts.");
        }
    }
}
