namespace SerbianJobFinder.Services;

/// <summary>
/// Restricts links read from a source to that source's own domain, so a
/// malformed or injected card cannot send the visitor to another site.
/// </summary>
internal static class SourceHost
{
    public static bool IsAllowed(Uri uri, string domain)
    {
        if (!uri.IsAbsoluteUri
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        var host = uri.IdnHost.TrimEnd('.');

        return host.Equals(domain, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);
    }
}
