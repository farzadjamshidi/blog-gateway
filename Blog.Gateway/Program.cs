using Blog.Gateway;
using Yarp.ReverseProxy.Forwarder;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

// Overrides YARP's default IForwarderHttpClientFactory registration —
// adds a per-cluster circuit breaker in front of Blog.API and
// blog-notifications (learning-notes/notes/46-resilience-polly.md).
builder.Services.AddSingleton<IForwarderHttpClientFactory, CircuitBreakerForwarderHttpClientFactory>();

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
app.MapReverseProxy();
app.MapHealthChecks("/health");

app.Run();
