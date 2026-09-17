var builder = WebApplication.CreateBuilder(args);

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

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
