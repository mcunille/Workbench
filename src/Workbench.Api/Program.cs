using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.OpenApi;
using Workbench.Api;

var builder = WebApplication.CreateBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("Workbench")
    ?? throw new InvalidOperationException("ConnectionStrings:Workbench is required.");

builder.Services.AddSingleton(new SupplierStore(connectionString));
builder.Services.AddSingleton(new BotCredentials(builder.Configuration.GetSection("Bots")));
builder.Services.AddAuthentication(BotAuthentication.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, BotAuthentication>(BotAuthentication.SchemeName, _ => { });
builder.Services.AddAuthorizationBuilder().AddPolicy(BotAuthentication.TenantPolicy,
    policy => policy.RequireAuthenticatedUser().RequireClaim(BotAuthentication.TenantClaim));
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks().AddCheck<SupplierDatabaseHealth>("suppliers", tags: ["ready"]);
builder.Services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
{
    document.Components ??= new OpenApiComponents();
    document.Components.SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme>
    {
        ["BotToken"] = new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer" },
    };
    foreach (var path in document.Paths.Where(path => path.Key.StartsWith("/api/", StringComparison.Ordinal)))
    {
        foreach (var operation in path.Value.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>())
        {
            operation.Security = [new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference("BotToken", document)] = [],
            }];
        }
    }
    return Task.CompletedTask;
}));

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();
app.MapOpenApi().AllowAnonymous();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });
app.MapSuppliers();
app.Run();

namespace Workbench.Api
{
    internal sealed class SupplierDatabaseHealth(SupplierStore suppliers) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken)
        {
            await suppliers.CheckConnectionAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
    }
}
