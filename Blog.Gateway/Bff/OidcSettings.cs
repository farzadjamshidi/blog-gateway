namespace Blog.Gateway.Bff;

// "Oidc" config section: the gateway as a confidential client of Keycloak.
public class OidcSettings
{
    public string Authority { get; set; } = "";
    public string? MetadataAddress { get; set; }
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public bool RequireHttpsMetadata { get; set; } = true;
    // Only these origins may be used as returnUrl (open-redirect protection).
    public string[] AllowedReturnOrigins { get; set; } = [];

    // Absolute URL on an allowed origin, else null. Missing → first allowed origin.
    public string? ValidateReturnUrl(string? returnUrl)
    {
        if (string.IsNullOrEmpty(returnUrl)) return AllowedReturnOrigins.FirstOrDefault();

        if (!Uri.TryCreate(returnUrl, UriKind.Absolute, out var uri)) return null;

        var origin = uri.GetLeftPart(UriPartial.Authority);
        return AllowedReturnOrigins.Any(o => string.Equals(o.TrimEnd('/'), origin, StringComparison.OrdinalIgnoreCase))
            ? uri.ToString()
            : null;
    }
}
