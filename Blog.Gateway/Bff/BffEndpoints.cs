using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;

namespace Blog.Gateway.Bff;

// The BFF/Token Handler pattern (learning-notes/notes/50-bff-token-handler.md):
// the browser never receives a token, only an HttpOnly session cookie.
// Login is at Keycloak (learning-notes/notes/53-keycloak-oidc.md, K4–K7).
public static class BffEndpoints
{
    public static void MapBffEndpoints(this WebApplication app)
    {
        // Redirect to Keycloak; after the code exchange, back to an allow-listed returnUrl.
        app.MapGet("/bff/login", (string? returnUrl, IOptions<OidcSettings> settings) =>
        {
            var target = settings.Value.ValidateReturnUrl(returnUrl);
            return target == null
                ? Results.BadRequest("returnUrl is not allowed.")
                : Results.Challenge(new AuthenticationProperties { RedirectUri = target },
                    [OpenIdConnectDefaults.AuthenticationScheme]);
        });

        // Same flow, but Keycloak opens its sign-up page (OIDC prompt=create).
        app.MapGet("/bff/register", (string? returnUrl, IOptions<OidcSettings> settings) =>
        {
            var target = settings.Value.ValidateReturnUrl(returnUrl);
            return target == null
                ? Results.BadRequest("returnUrl is not allowed.")
                : Results.Challenge(new OpenIdConnectChallengeProperties { RedirectUri = target, Prompt = "create" },
                    [OpenIdConnectDefaults.AuthenticationScheme]);
        });

        // POST only: a cross-site form can't send our SameSite=Lax cookie (logout CSRF).
        // Ends the local session and the Keycloak SSO session, then returns to returnUrl.
        app.MapPost("/bff/logout", async (HttpContext context, IOptions<OidcSettings> settings) =>
        {
            var target = settings.Value.ValidateReturnUrl(context.Request.Query["returnUrl"]);
            if (target == null) return Results.BadRequest("returnUrl is not allowed.");

            var auth = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            if (!auth.Succeeded) return Results.Redirect(target);

            return Results.SignOut(new AuthenticationProperties { RedirectUri = target },
                [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme]);
        });

        // blog-blazor's "am I logged in": only if the session's token is still usable (refreshed if needed).
        app.MapGet("/bff/me", async (HttpContext context, AccessTokenProvider tokens) =>
        {
            var auth = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            if (!auth.Succeeded) return Results.Unauthorized();

            // Session exists but the token can't be refreshed (Keycloak session ended): logged out.
            if (await tokens.GetAccessTokenAsync(context) == null)
            {
                await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return Results.Unauthorized();
            }

            return Results.Ok(new MeResponse(auth.Principal!.FindFirst("name")?.Value,
                auth.Principal.FindFirst("email")?.Value));
        });
    }

    private record MeResponse(string? Name, string? Email);
}
