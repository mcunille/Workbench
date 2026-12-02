using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Workbench.Api;

internal sealed class BotCredentials
{
    private readonly Dictionary<string, Guid> tenantsByHash = new(StringComparer.OrdinalIgnoreCase);

    public BotCredentials(IConfigurationSection configuration)
    {
        foreach (var bot in configuration.GetChildren())
        {
            var hash = bot["TokenSha256"];
            if (!Guid.TryParse(bot["TenantId"], out var tenantId) || tenantId == Guid.Empty ||
                !IsToken(hash) || !tenantsByHash.TryAdd(hash!, tenantId))
            {
                throw new InvalidOperationException("Each bot needs a nonempty tenant ID and a distinct SHA-256 token hash.");
            }
        }

        if (tenantsByHash.Count == 0)
        {
            throw new InvalidOperationException("Configure at least one bot in the Bots section.");
        }
    }

    public bool TryAuthenticate(string? token, out Guid tenantId)
    {
        tenantId = Guid.Empty;
        return IsToken(token) &&
            tenantsByHash.TryGetValue(Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token!))), out tenantId);
    }

    private static bool IsToken(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigit);
}

internal sealed class BotAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    BotCredentials credentials) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Bearer";
    public const string TenantClaim = "workbench:tenant";
    public const string TenantPolicy = "BotTenant";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var header))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (!string.Equals(header.Scheme, SchemeName, StringComparison.OrdinalIgnoreCase) ||
            !credentials.TryAuthenticate(header.Parameter, out var tenantId))
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid bot credential."));
        }

        var identity = new ClaimsIdentity([new Claim(TenantClaim, tenantId.ToString())], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = SchemeName;
        return base.HandleChallengeAsync(properties);
    }
}
