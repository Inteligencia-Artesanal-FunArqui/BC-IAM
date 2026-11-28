namespace OsitoPolar.IAM.Service.Infrastructure.Security;

/// <summary>Allow-list of origins accepted for checkout success/cancel URLs (config: Payments:AllowedRedirectOrigins, comma-separated).</summary>
public class RedirectUrlPolicy
{
    private readonly HashSet<string> _origins;

    public RedirectUrlPolicy(IEnumerable<string> origins)
    {
        _origins = origins
            .SelectMany(o => (o ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(o => o.TrimEnd('/').ToLowerInvariant())
            .ToHashSet();
    }

    public bool IsAllowed(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
        return _origins.Contains(uri.GetLeftPart(UriPartial.Authority).ToLowerInvariant());
    }
}
