namespace NuXe.Core;

public enum NavigationKind
{
    /// <summary>The URI has no navigational meaning (for example about:blank).</summary>
    Ignore,
    /// <summary>An official X/Twitter web destination that belongs in the app.</summary>
    Internal,
    /// <summary>An identity-provider destination used by X's own sign-in flow.</summary>
    Auth,
    /// <summary>An external destination for the default browser or registered protocol handler.</summary>
    External,
    /// <summary>A script, local file or unknown scheme that must never be handed to the shell.</summary>
    UnsupportedScheme
}

/// <summary>
/// Pure navigation decisions shared by top-level navigation and new-window requests.
/// It only ever admits official X hosts, known identity providers and safe external links.
/// </summary>
public static class NavigationPolicy
{
    private static readonly string[] XDomains = ["x.com", "twitter.com"];

    private static readonly HashSet<string> AuthHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "accounts.google.com",
        "accounts.googleusercontent.com",
        "accounts.youtube.com",
        "appleid.apple.com",
        "idmsa.apple.com"
    };

    private static readonly HashSet<string> SafeExternalSchemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "http", "https", "mailto", "tel", "sms", "magnet", "webcal"
    };

    public static bool IsXHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var normalized = NormalizeHost(host);
        foreach (var domain in XDomains)
        {
            if (normalized.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
                normalized.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsAuthHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        return AuthHosts.Contains(NormalizeHost(host));
    }

    public static NavigationKind Classify(Uri? uri)
    {
        if (uri is null)
        {
            return NavigationKind.Ignore;
        }

        if (!uri.IsAbsoluteUri)
        {
            return NavigationKind.UnsupportedScheme;
        }

        if (uri.Scheme.Equals(Uri.UriSchemeAbout, StringComparison.OrdinalIgnoreCase))
        {
            return uri.OriginalString.Equals("about:blank", StringComparison.OrdinalIgnoreCase)
                ? NavigationKind.Ignore
                : NavigationKind.UnsupportedScheme;
        }

        if (uri.IsAbsoluteUri && uri.Scheme is "http" or "https")
        {
            if (IsXHost(uri.Host))
            {
                return NavigationKind.Internal;
            }

            return IsAuthHost(uri.Host) ? NavigationKind.Auth : NavigationKind.External;
        }

        if (!string.IsNullOrWhiteSpace(uri.Scheme) && SafeExternalSchemes.Contains(uri.Scheme))
        {
            return NavigationKind.External;
        }

        return NavigationKind.UnsupportedScheme;
    }

    public static NavigationKind Classify(string? uriText)
    {
        if (string.IsNullOrWhiteSpace(uriText))
        {
            return NavigationKind.Ignore;
        }

        return Uri.TryCreate(uriText, UriKind.Absolute, out var uri)
            ? Classify(uri)
            : NavigationKind.UnsupportedScheme;
    }

    /// <summary>
    /// Decides how a link should be opened outside the WebView. Only external and safe
    /// protocol destinations are launched; internal/auth destinations are never sent away.
    /// </summary>
    public static bool ShouldLaunchExternally(Uri? uri)
    {
        return Classify(uri) == NavigationKind.External;
    }

    private static string NormalizeHost(string host)
    {
        return host.Trim().TrimEnd('.').ToLowerInvariant();
    }
}
