using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using StackExchange.Redis;

namespace Blog.Gateway.Bff;

// Cookie session + OpenID Connect (Authorization Code + PKCE) against Keycloak (learning-notes 53, K4).
public static class OidcSetup
{
    public const string AuthCookieName = "bff_auth";
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(60);

    public static void AddBffOidc(this WebApplicationBuilder builder, string? redisConnectionString)
    {
        var section = builder.Configuration.GetSection("Oidc");
        var settings = section.Get<OidcSettings>()
            ?? throw new InvalidOperationException("Missing 'Oidc' configuration section.");
        builder.Services.Configure<OidcSettings>(section);

        // Keys that encrypt the auth cookie: shared in Redis so restarts don't log everyone out.
        var dataProtection = builder.Services.AddDataProtection().SetApplicationName("blog-gateway");
        if (!string.IsNullOrEmpty(redisConnectionString))
        {
            dataProtection.PersistKeysToStackExchangeRedis(
                ConnectionMultiplexer.Connect(redisConnectionString), "blog-gateway:DataProtection-Keys");
        }

        builder.Services.AddSingleton<RedisTicketStore>();
        builder.Services.AddScoped<AccessTokenProvider>();

        builder.Services
            .AddAuthentication(options =>
            {
                options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
            })
            .AddCookie(options =>
            {
                options.Cookie.Name = AuthCookieName;
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.ExpireTimeSpan = SessionLifetime;
                options.SlidingExpiration = true;
                // An API caller without a session gets 401, not a redirect page.
                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
            })
            .AddOpenIdConnect(options =>
            {
                options.Authority = settings.Authority;
                if (!string.IsNullOrEmpty(settings.MetadataAddress)) options.MetadataAddress = settings.MetadataAddress;
                options.RequireHttpsMetadata = settings.RequireHttpsMetadata;
                options.ClientId = settings.ClientId;
                options.ClientSecret = settings.ClientSecret;

                options.ResponseType = OpenIdConnectResponseType.Code;
                options.UsePkce = true;
                // Code comes back as a top-level GET redirect, so SameSite=Lax cookies are sent.
                options.ResponseMode = OpenIdConnectResponseMode.Query;
                options.Scope.Clear();
                options.Scope.Add("openid");
                options.Scope.Add("profile");
                options.Scope.Add("email");

                options.SaveTokens = true;
                options.GetClaimsFromUserInfoEndpoint = false;
                options.MapInboundClaims = false;
                options.TokenValidationParameters.NameClaimType = "name";

                // Default SameSite=None needs Secure (HTTPS); Lax works on plain-HTTP dev and with query mode.
                options.CorrelationCookie.SameSite = SameSiteMode.Lax;
                options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.NonceCookie.SameSite = SameSiteMode.Lax;
                options.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            });

        builder.Services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
            .Configure<RedisTicketStore>((options, store) => options.SessionStore = store);
    }
}
