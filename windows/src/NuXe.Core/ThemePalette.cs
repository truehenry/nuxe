using System.Globalization;
using System.Text.RegularExpressions;

namespace NuXe.Core;

public readonly record struct RgbColor(byte R, byte G, byte B, byte A = 255)
{
    public bool IsTransparent => A == 0;
}

public sealed record TitleBarTheme(
    RgbColor Background,
    RgbColor Foreground,
    RgbColor InactiveForeground,
    RgbColor HoverBackground,
    RgbColor PressedBackground,
    bool IsDark);

/// <summary>
/// Parses colors reported by X's own computed styles and derives matching window chrome colors.
/// X's Dark, Dim and Lights out themes all have a dark computed background, so chrome follows
/// the actual rendered background instead of a hard-coded theme name.
/// </summary>
public static partial class ThemePalette
{
    private static readonly RgbColor LightBackground = new(255, 255, 255);
    private static readonly RgbColor DarkBackground = new(0, 0, 0);
    private static readonly RgbColor LightForeground = new(15, 20, 25);
    private static readonly RgbColor DarkForeground = new(255, 255, 255);

    public static bool TryParseHex(string? value, out RgbColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var text = value.Trim();
        if (text.StartsWith('#'))
        {
            text = text[1..];
        }

        if (text.Length is 3 or 4)
        {
            Span<char> expanded = stackalloc char[text.Length * 2];
            for (var i = 0; i < text.Length; i++)
            {
                expanded[i * 2] = text[i];
                expanded[i * 2 + 1] = text[i];
            }

            text = new string(expanded);
        }

        if (text.Length is not (6 or 8))
        {
            return false;
        }

        if (!byte.TryParse(text[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) ||
            !byte.TryParse(text[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) ||
            !byte.TryParse(text[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
        {
            return false;
        }

        byte a = 255;
        if (text.Length == 8 &&
            !byte.TryParse(text[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out a))
        {
            return false;
        }

        color = new RgbColor(r, g, b, a);
        return true;
    }

    public static bool TryParseCssColor(string? value, out RgbColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var text = value.Trim();
        if (text.StartsWith('#'))
        {
            return TryParseHex(text, out color);
        }

        var match = CssRgbRegex().Match(text);
        if (!match.Success)
        {
            return false;
        }

        if (!TryParseChannel(match.Groups[1].Value, out var r) ||
            !TryParseChannel(match.Groups[2].Value, out var g) ||
            !TryParseChannel(match.Groups[3].Value, out var b))
        {
            return false;
        }

        byte a = 255;
        if (match.Groups[4].Success)
        {
            var alphaText = match.Groups[4].Value.Trim();
            double alpha;
            if (alphaText.EndsWith('%'))
            {
                if (!double.TryParse(alphaText[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var percent))
                {
                    return false;
                }

                alpha = percent / 100d;
            }
            else if (!double.TryParse(alphaText, NumberStyles.Float, CultureInfo.InvariantCulture, out alpha))
            {
                return false;
            }

            a = (byte)Math.Clamp(Math.Round(alpha * 255d), 0, 255);
        }

        color = new RgbColor(r, g, b, a);
        return true;
    }

    public static bool IsDark(RgbColor color)
    {
        // Perceived brightness (ITU-R BT.601) is plenty for picking readable chrome contrast.
        var brightness = (0.299 * color.R + 0.587 * color.G + 0.114 * color.B) / 255d;
        return brightness < 0.5d;
    }

    public static RgbColor DefaultBackground(bool systemDark)
    {
        return systemDark ? DarkBackground : LightBackground;
    }

    public static TitleBarTheme ForBackground(RgbColor background)
    {
        var opaqueBackground = new RgbColor(background.R, background.G, background.B);
        var dark = IsDark(opaqueBackground);
        var foreground = dark ? DarkForeground : LightForeground;
        var inactive = new RgbColor(foreground.R, foreground.G, foreground.B, 150);
        var hover = new RgbColor(foreground.R, foreground.G, foreground.B, 28);
        var pressed = new RgbColor(foreground.R, foreground.G, foreground.B, 46);

        return new TitleBarTheme(opaqueBackground, foreground, inactive, hover, pressed, dark);
    }

    private static bool TryParseChannel(string raw, out byte channel)
    {
        channel = 0;
        var text = raw.Trim();
        double value;
        if (text.EndsWith('%'))
        {
            if (!double.TryParse(text[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var percent))
            {
                return false;
            }

            value = percent * 2.55d;
        }
        else if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
        {
            return false;
        }

        channel = (byte)Math.Clamp(Math.Round(value), 0, 255);
        return true;
    }

    [GeneratedRegex(@"^rgba?\(\s*([0-9.]+%?)\s*[,\s]\s*([0-9.]+%?)\s*[,\s]\s*([0-9.]+%?)(?:\s*[,/]\s*([0-9.]+%?))?\s*\)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CssRgbRegex();
}
