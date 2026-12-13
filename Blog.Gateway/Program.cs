using System.Net.Http.Headers;
using Blog.Gateway;
using Blog.Gateway.Bff;
using Blog.Gateway.Setup;
using Microsoft.Extensions.Caching.Distributed;
using Serilog;
using Yarp.ReverseProxy.Forwarder;
using Yarp.ReverseProxy.Transforms;

var builder = WebApplication.CreateBuilder(args);

// Same shared MongoDB log store Blog.API writes to
// (learning-notes/notes/49-distributed-tracing-correlation-ids.md) —
// DatabaseType: None by default, so plain `dotnet run` behavior is
// unchanged without Docker.
builder.Services.AddSerilog();
SerilogSetup.AddSerilog(builder.Configuration.GetSection("Logs").Get<LogSetupConfig>()!);
builder.Host.UseSerilog();

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddTransforms(transformBuilderContext =>
    {
        // BFF/Token Handler pattern (learning-notes/notes/50-bff-token-handler.md):
        // the browser only ever holds an HttpOnly session cookie. Here —
        // server-side, not limited by browser header restrictions like a
        // WebSocket handshake would be — the real JWT is looked up from
        // the session store and attached to the proxied request, for
        // both the REST routes and the SignalR hub routes alike.
        // Runs once per proxied request, for every route (both /api/*
        // and /notification*) — this one transform is what makes both
        // REST calls and the SignalR hub connection authenticated again
        // after blog-blazor stopped attaching a Bearer header itself.
        transformBuilderContext.AddRequestTransform(async transformContext =>
        {
            // OIDC session first (K4): its access token, refreshed when near expiry.
            var oidcToken = await transformContext.HttpContext.RequestServices
                .GetRequiredService<AccessTokenProvider>().GetAccessTokenAsync(transformContext.HttpContext);
            if (oidcToken != null)
            {
                transformContext.ProxyRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", oidcToken);
                return;
            }

            // No cookie at all (anonymous request, or a caller that
            // never logged in) — leave the request as-is. Blog.API's own
            // [Authorize] then 401s it, same as it always would have.
            if (!transformContext.HttpContext.Request.Cookies.TryGetValue(
                    BffEndpoints.SessionCookieName, out var sessionId))
            {
                return;
            }

            // Session id present but not found (expired, evicted, or
            // just made up) — GetStringAsync returns null/empty, and we
            // fall through without setting a header, same as the
            // no-cookie case above.
            var cache = transformContext.HttpContext.RequestServices.GetRequiredService<IDistributedCache>();
            var token = await cache.GetStringAsync(sessionId);

            if (!string.IsNullOrEmpty(token))
            {
                // The real JWT, attached to the *outgoing* request only
                // — transformContext.ProxyRequest is what YARP is about
                // to send to Blog.API/blog-notifications, never anything
                // that reaches back to the browser.
                transformContext.ProxyRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }
        });
    });

// Overrides YARP's default IForwarderHttpClientFactory registration —
// adds a per-cluster circuit breaker in front of Blog.API and
// blog-notifications (learning-notes/notes/46-resilience-polly.md).
builder.Services.AddSingleton<IForwarderHttpClientFactory, CircuitBreakerForwarderHttpClientFactory>();

// The BFF's session store — same Redis instance and fallback idiom as
// Blog.API's CachingRegistrar.cs: real Redis when configured, in-process
// otherwise, so plain `dotnet run` without Docker still works.
var redisConnectionString = builder.Configuration["Redis:ConnectionString"];

if (!string.IsNullOrEmpty(redisConnectionString))
{
    builder.Services.AddStackExchangeRedisCache(options =>
    {
        options.Configuration = redisConnectionString;
    });
}
else
{
    builder.Services.AddDistributedMemoryCache();
}

// Login through Keycloak (Authorization Code + PKCE), session ticket in Redis.
builder.AddBffOidc(redisConnectionString);

// Plain, unnamed HttpClient factory — used by BffEndpoints.cs to forward
// login/register requests to Blog.API. Deliberately separate from YARP's
// own proxying (this is a real outgoing call the BFF endpoints make
// themselves, not a route being proxied).
builder.Services.AddHttpClient();

// Mirrors the permissive Dev CORS policy already used in Blog.API and
// blog-notifications — this gateway is now the actual cross-origin
// boundary from the browser's perspective.
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyMethod().AllowAnyHeader().AllowCredentials().SetIsOriginAllowed(_ => true);
    });
});

builder.Services.AddHealthChecks();

var app = builder.Build();

// Deliberately no UseHttpsRedirection() — same Docker-HTTP-only
// reasoning as Blog.API and blog-notifications
// (learning-notes/notes/39-docker-containerization.md).
app.UseCors();
app.UseAuthentication();
app.MapBffEndpoints();
app.MapReverseProxy();
app.MapHealthChecks("/health");

app.Run();
