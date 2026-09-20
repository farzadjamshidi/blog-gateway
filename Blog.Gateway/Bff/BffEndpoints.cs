using System.Net.Http.Json;
using Microsoft.Extensions.Caching.Distributed;

namespace Blog.Gateway.Bff;

// The BFF/Token Handler pattern (learning-notes/notes/50-bff-token-handler.md):
// the browser never receives the JWT at all, only an HttpOnly session
// cookie. The real token lives server-side, in the same IDistributedCache
// Blog.API's own caching already uses.
public static class BffEndpoints
{
    public const string SessionCookieName = "bff_session";
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(60);

    public static void MapBffEndpoints(this WebApplication app)
    {
        // Reuses the exact address already configured for YARP's own
        // blog-api cluster (learning-notes/notes/45-api-gateway-in-practice.md)
        // instead of a second, separately-configured value — one source
        // of truth for "where is Blog.API."
        var blogApiAddress = app.Configuration["ReverseProxy:Clusters:blog-api:Destinations:destination1:Address"]
            ?? throw new InvalidOperationException("blog-api cluster address is not configured.");

        // These two are the only endpoints that ever see a real JWT —
        // everywhere else in this file, and everywhere in blog-blazor,
        // only ever sees the opaque session id.
        app.MapPost("/bff/login", async (HttpContext context, IHttpClientFactory httpClientFactory, IDistributedCache cache) =>
            await ForwardAndIssueSession(context, httpClientFactory, cache, blogApiAddress, "api/v1/Identity/login"));

        app.MapPost("/bff/register", async (HttpContext context, IHttpClientFactory httpClientFactory, IDistributedCache cache) =>
            await ForwardAndIssueSession(context, httpClientFactory, cache, blogApiAddress, "api/v1/Identity/register"));

        // Deletes server-side state, not just the cookie — a stolen
        // cookie alone is useless once the session it points at no
        // longer resolves to a token.
        app.MapPost("/bff/logout", async (HttpContext context, IDistributedCache cache) =>
        {
            if (context.Request.Cookies.TryGetValue(SessionCookieName, out var sessionId))
            {
                await cache.RemoveAsync(sessionId);
            }

            context.Response.Cookies.Delete(SessionCookieName);
            return Results.Ok();
        });

        // What blog-blazor's CustomAuthenticationStateProvider calls to
        // answer "is the current user logged in" — a presence check
        // against the session store, not full JWT validation (the token
        // itself isn't parsed or checked for expiry here). Matches the
        // fidelity of the auth state this replaced, which never
        // inspected the token either.
        app.MapGet("/bff/me", async (HttpContext context, IDistributedCache cache) =>
        {
            if (!context.Request.Cookies.TryGetValue(SessionCookieName, out var sessionId))
            {
                return Results.Unauthorized();
            }

            var token = await cache.GetStringAsync(sessionId);
            return string.IsNullOrEmpty(token) ? Results.Unauthorized() : Results.Ok();
        });
    }

    // Shared by /bff/login and /bff/register — both need the same shape:
    // forward credentials to Blog.API untouched, and if it succeeds,
    // convert its JWT response into a session cookie instead of handing
    // the token back to the browser.
    private static async Task<IResult> ForwardAndIssueSession(
        HttpContext context,
        IHttpClientFactory httpClientFactory,
        IDistributedCache cache,
        string blogApiAddress,
        string blogApiPath)
    {
        // Raw pass-through of the request body — Login/Register DTOs
        // already match Blog.API's shape byte-for-byte, so there's
        // nothing to transform, just relay it.
        var client = httpClientFactory.CreateClient();
        var upstreamResponse = await client.PostAsync(
            new Uri(new Uri(blogApiAddress), blogApiPath),
            new StreamContent(context.Request.Body)
            {
                Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json") }
            });

        // Bad credentials, validation errors, etc. — relay Blog.API's
        // real status code and body unchanged; no cookie gets set.
        if (!upstreamResponse.IsSuccessStatusCode)
        {
            context.Response.StatusCode = (int)upstreamResponse.StatusCode;
            return Results.Text(await upstreamResponse.Content.ReadAsStringAsync(), "application/json");
        }

        var tokenResponse = await upstreamResponse.Content.ReadFromJsonAsync<TokenResponse>();
        if (string.IsNullOrEmpty(tokenResponse?.Token))
        {
            return Results.BadRequest();
        }

        // The session id is just a random, meaningless lookup key — it
        // encodes nothing about the user, unlike a JWT. Stealing this
        // cookie only matters while the session is still alive server-side.
        var sessionId = Guid.NewGuid().ToString("N");
        await cache.SetStringAsync(
            sessionId,
            tokenResponse.Token,
            new DistributedCacheEntryOptions { SlidingExpiration = SessionLifetime });

        // HttpOnly: JavaScript can never read this cookie, even via XSS
        // — the entire point of this whole pattern. SameSite=Lax is
        // enough here because blog-blazor and blog-gateway are
        // different origins but the same site (both "localhost"
        // locally, learning-notes/notes/50-bff-token-handler.md). Secure
        // reflects whether *this* request came in over HTTPS, so it's
        // correct automatically in both plain-HTTP local Dev and a real
        // HTTPS deployment — no hardcoded environment check.
        context.Response.Cookies.Append(SessionCookieName, sessionId, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = context.Request.IsHttps,
            Expires = DateTimeOffset.UtcNow.Add(SessionLifetime)
        });

        return Results.Ok();
    }

    // Mirrors Blog.API's RegisterUserDtoRes shape — just the one field
    // this endpoint actually needs to read back out.
    private record TokenResponse(string Token);
}
