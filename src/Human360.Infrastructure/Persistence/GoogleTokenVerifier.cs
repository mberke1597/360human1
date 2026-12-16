using Human360.Application.Abstractions;
using Human360.Application.Auth;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Human360.Infrastructure.Persistence;

/// <summary>Source of Google's token signing keys. Replaced in tests by a locally generated key.</summary>
public interface IGoogleSigningKeyProvider
{
    Task<IReadOnlyCollection<SecurityKey>> GetKeysAsync(CancellationToken ct = default);

    /// <summary>Called when a token names an unknown key: Google may have rotated, so fetch the key set again.</summary>
    void RequestRefresh();
}

/// <summary>Google's keys from its OpenID configuration; cached and refreshed by the configuration manager.</summary>
public sealed class GoogleOpenIdKeyProvider : IGoogleSigningKeyProvider
{
    public const string ConfigurationUrl = "https://accounts.google.com/.well-known/openid-configuration";

    private readonly ConfigurationManager<OpenIdConnectConfiguration> _manager = new(
        ConfigurationUrl, new OpenIdConnectConfigurationRetriever(), new HttpDocumentRetriever { RequireHttps = true })
    {
        AutomaticRefreshInterval = TimeSpan.FromHours(6),
        RefreshInterval = TimeSpan.FromMinutes(5),
    };

    public async Task<IReadOnlyCollection<SecurityKey>> GetKeysAsync(CancellationToken ct = default) =>
        (await _manager.GetConfigurationAsync(ct)).SigningKeys.ToList();

    public void RequestRefresh() => _manager.RequestRefresh();
}

/// <summary>
/// Verifies a Google ID token: RS256 signature against Google's keys, issuer accounts.google.com (with or without https://),
/// audience one of <see cref="AuthOptions.GoogleClientIds"/>, not expired (1 minute skew). Anything else returns null.
/// </summary>
public sealed class GoogleTokenVerifier(IGoogleSigningKeyProvider keys, AuthOptions options) : IGoogleTokenVerifier
{
    public async Task<GoogleIdentity?> VerifyAsync(string idToken, CancellationToken ct = default)
    {
        if (options.GoogleClientIds.Count == 0) return null;
        var handler = new JsonWebTokenHandler();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var parameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuers = ["accounts.google.com", "https://accounts.google.com"],
                ValidateAudience = true,
                ValidAudiences = options.GoogleClientIds,
                ValidateLifetime = true,
                RequireExpirationTime = true,
                RequireSignedTokens = true,
                ValidateIssuerSigningKey = true,
                IssuerSigningKeys = await keys.GetKeysAsync(ct),
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                ClockSkew = TimeSpan.FromMinutes(1),
            };
            var result = await handler.ValidateTokenAsync(idToken, parameters);
            if (result.IsValid) return ToIdentity(result.Claims);
            if (attempt == 0 && result.Exception is SecurityTokenSignatureKeyNotFoundException)
            {
                keys.RequestRefresh();
                continue;
            }
            return null;
        }
        return null;
    }

    private static GoogleIdentity? ToIdentity(IDictionary<string, object> claims)
    {
        var sub = Text(claims, "sub");
        if (string.IsNullOrWhiteSpace(sub)) return null;
        return new GoogleIdentity(sub, Text(claims, "email"), string.Equals(Text(claims, "email_verified"), "true", StringComparison.OrdinalIgnoreCase));
    }

    private static string? Text(IDictionary<string, object> claims, string name) =>
        claims.TryGetValue(name, out var v) ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null;
}
