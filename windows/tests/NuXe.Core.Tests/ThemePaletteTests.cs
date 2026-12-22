using NuXe.Core;
using Xunit;

namespace NuXe.Core.Tests;

public sealed class ThemePaletteTests
{
    [Theory]
    [InlineData("rgb(21, 32, 43)", 21, 32, 43)]
    [InlineData("rgba(255, 255, 255, 1)", 255, 255, 255)]
    [InlineData("rgb(0 0 0 / 100%)", 0, 0, 0)]
    [InlineData("#15202b", 21, 32, 43)]
    [InlineData("#fff", 255, 255, 255)]
    public void ParsesCssColorsReportedByTheWebsite(string value, byte r, byte g, byte b)
    {
        Assert.True(ThemePalette.TryParseCssColor(value, out var color));
        Assert.Equal(new RgbColor(r, g, b), color);
    }

    [Fact]
    public void PreservesTransparencySoCallersCanSkipTransparentBackgrounds()
    {
        Assert.True(ThemePalette.TryParseCssColor("rgba(0, 0, 0, 0)", out var color));
        Assert.True(color.IsTransparent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("transparent")]
    [InlineData("not-a-color")]
    [InlineData("#12")]
    [InlineData("#gggggg")]
    [InlineData("rgb(999, 0, 0, 0, 0)")]
    public void RejectsMalformedColors(string value)
    {
        Assert.False(ThemePalette.TryParseCssColor(value, out _));
    }

    [Fact]
    public void LightsOutThemeGetsWhiteChrome()
    {
        var theme = ThemePalette.ForBackground(new RgbColor(0, 0, 0));

        Assert.True(theme.IsDark);
        Assert.Equal(new RgbColor(255, 255, 255), theme.Foreground);
        Assert.Equal(new RgbColor(0, 0, 0), theme.Background);
        Assert.True(theme.HoverBackground.A > 0);
        Assert.True(theme.PressedBackground.A > theme.HoverBackground.A);
    }

    [Fact]
    public void DimThemeIsTreatedAsDark()
    {
        var theme = ThemePalette.ForBackground(new RgbColor(21, 32, 43));

        Assert.True(theme.IsDark);
        Assert.Equal(new RgbColor(255, 255, 255), theme.Foreground);
        Assert.Equal(new RgbColor(21, 32, 43), theme.Background);
    }

    [Fact]
    public void LightThemeGetsDarkChrome()
    {
        var theme = ThemePalette.ForBackground(new RgbColor(255, 255, 255));

        Assert.False(theme.IsDark);
        Assert.Equal(new RgbColor(15, 20, 25), theme.Foreground);
        Assert.Equal(new RgbColor(255, 255, 255), theme.Background);
    }

    [Fact]
    public void DefaultBackgroundFollowsSystemMode()
    {
        Assert.Equal(new RgbColor(0, 0, 0), ThemePalette.DefaultBackground(true));
        Assert.Equal(new RgbColor(255, 255, 255), ThemePalette.DefaultBackground(false));
    }
}
