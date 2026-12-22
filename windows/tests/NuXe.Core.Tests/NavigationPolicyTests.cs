using NuXe.Core;
using Xunit;

namespace NuXe.Core.Tests;

public sealed class NavigationPolicyTests
{
    [Theory]
    [InlineData("https://x.com/home")]
    [InlineData("https://www.x.com/explore")]
    [InlineData("https://mobile.twitter.com/home")]
    [InlineData("https://twitter.com/i/flow/login")]
    [InlineData("https://x.com/messages/123")]
    public void OfficialXDestinationsStayInTheApp(string url)
    {
        Assert.Equal(NavigationKind.Internal, NavigationPolicy.Classify(url));
    }

    [Theory]
    [InlineData("https://accounts.google.com/o/oauth2/v2/auth")]
    [InlineData("https://accounts.googleusercontent.com/foo")]
    [InlineData("https://appleid.apple.com/auth/authorize")]
    public void IdentityProvidersUsedByXStayInTheWebView(string url)
    {
        Assert.Equal(NavigationKind.Auth, NavigationPolicy.Classify(url));
    }

    [Theory]
    [InlineData("https://example.com/")]
    [InlineData("https://evilx.com/")]
    [InlineData("https://x.com.evil.example/")]
    [InlineData("https://notx.com/")]
    [InlineData("https://t.co/abc")]
    public void ExternalWebLinksAreSentToTheDefaultBrowser(string url)
    {
        var uri = new Uri(url);
        Assert.Equal(NavigationKind.External, NavigationPolicy.Classify(uri));
        Assert.True(NavigationPolicy.ShouldLaunchExternally(uri));
    }

    [Theory]
    [InlineData("mailto:someone@example.com")]
    [InlineData("tel:+15551234567")]
    [InlineData("magnet:?xt=urn:btih:example")]
    public void SafeExternalProtocolsAreLaunchedExternally(string url)
    {
        Assert.Equal(NavigationKind.External, NavigationPolicy.Classify(url));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,hello")]
    [InlineData("file:///C:/Windows/System32/")]
    [InlineData("ms-settings:privacy")]
    [InlineData("not a uri")]
    public void DangerousOrUnknownSchemesAreBlocked(string url)
    {
        Assert.Equal(NavigationKind.UnsupportedScheme, NavigationPolicy.Classify(url));
        Assert.False(NavigationPolicy.ShouldLaunchExternally(Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri : null));
    }

    [Fact]
    public void BlankAndEmptyUrisAreIgnored()
    {
        Assert.Equal(NavigationKind.Ignore, NavigationPolicy.Classify((Uri?)null));
        Assert.Equal(NavigationKind.Ignore, NavigationPolicy.Classify("about:blank"));
    }

    [Fact]
    public void RelativeUrisAreNeverClassifiedAsInternalOrExternal()
    {
        Assert.Equal(NavigationKind.UnsupportedScheme, NavigationPolicy.Classify(new Uri("/home", UriKind.Relative)));
    }
}
