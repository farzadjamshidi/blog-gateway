using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;

namespace Blog.Gateway.Bff;

// Returns the session's access token, refreshing it at Keycloak shortly before it expires.
public class AccessTokenProvider(
    RedisTicketStore ticketStore,
    IHttpClientFactory httpClientFactory,
    IOptionsMonitor<OpenIdConnectOptions> oidcOptions,
    IOptions<OidcSettings> settings,
    ILogger<AccessTokenProvider> logger)
{
    private static readonly TimeSpan RefreshBefore = TimeSpan.FromSeconds(30);

    public async Task<string?> GetAccessTokenAsync(HttpContext context)
    {
        var result = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (!result.Succeeded || result.Properties == null) return null;

        var properties = result.Properties;
        var accessToken = properties.GetTokenValue("access_token");
        var expiresAt = DateTimeOffset.TryParse(properties.GetTokenValue("expires_at"),
            CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var e) ? e : DateTimeOffset.MinValue;

        if (accessToken != null && expiresAt - DateTimeOffset.UtcNow > RefreshBefore) return accessToken;

        var refreshed = await RefreshAsync(properties.GetTokenValue("refresh_token"), context.RequestAborted);
        if (refreshed == null) return null;

        properties.StoreTokens(new[]
        {
            new AuthenticationToken { Name = "access_token", Value = refreshed.AccessToken },
            new AuthenticationToken { Name = "refresh_token", Value = refreshed.RefreshToken ?? properties.GetTokenValue("refresh_token")! },
            new AuthenticationToken { Name = "id_token", Value = refreshed.IdToken ?? properties.GetTokenValue("id_token")! },
            new AuthenticationToken { Name = "token_type", Value = "Bearer" },
            new AuthenticationToken
            {
                Name = "expires_at",
                Value = DateTimeOffset.UtcNow.AddSeconds(refreshed.ExpiresIn).ToString("o", CultureInfo.InvariantCulture)
            }
        });

        // Same session key: the browser's cookie stays valid, parallel requests keep working.
        if (properties.Items.TryGetValue(RedisTicketStore.SessionKeyItem, out var sessionKey) && sessionKey != null)
        {
            await ticketStore.RenewAsync(sessionKey,
                new AuthenticationTicket(result.Principal!, properties, CookieAuthenticationDefaults.AuthenticationScheme));
        }

        logger.LogInformation("Refreshed access token for session user {Subject}",
            result.Principal!.FindFirst("sub")?.Value);
        return refreshed.AccessToken;
    }

    private async Task<TokenResponse?> RefreshAsync(string? refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(refreshToken)) return null;

        var oidc = oidcOptions.Get(OpenIdConnectDefaults.AuthenticationScheme);
        var configuration = await oidc.ConfigurationManager!.GetConfigurationAsync(ct);

        var response = await httpClientFactory.CreateClient().PostAsync(configuration.TokenEndpoint,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = refreshToken,
                ["client_id"] = settings.Value.ClientId,
                ["client_secret"] = settings.Value.ClientSecret
            }), ct);

        if (!response.IsSuccessStatusCode)
        {
            // Usually the Keycloak session ended: the request goes on without a token → 401 → log in again.
            logger.LogWarning("Token refresh failed with {StatusCode}", (int)response.StatusCode);
            return null;
        }

        return await response.Content.ReadFromJsonAsync<TokenResponse>(ct);
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("id_token")] string? IdToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
