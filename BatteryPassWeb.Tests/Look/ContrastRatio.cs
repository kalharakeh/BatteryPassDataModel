using System.Globalization;
using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Look;

/// <summary>WCAG contrast of two "#rrggbb" colours, and the stylesheets' text, for the Look tests (package E4).</summary>
internal static class ContrastRatio
{
    public static double Between(string one, string other)
    {
        var (high, low) = (Luminance(one), Luminance(other));
        return (Math.Max(high, low) + 0.05) / (Math.Min(high, low) + 0.05);
    }

    public static string Css(string file) =>
        File.ReadAllText(DppTestFiles.RepoFile("web", "wwwroot", "css", file)).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>The value of a custom property inside the first block that starts with <paramref name="blockStart"/>.</summary>
    public static string Variable(string css, string blockStart, string name)
    {
        var start = css.IndexOf(blockStart, StringComparison.Ordinal);
        Assert.True(start >= 0, blockStart);
        var block = css[start..css.IndexOf('}', start)];
        var from = block.IndexOf($"{name}:", StringComparison.Ordinal);
        Assert.True(from >= 0, $"{name} in {blockStart}");
        return block[(from + name.Length + 1)..block.IndexOf(';', from)].Trim();
    }

    /// <summary>A property's value in the first rule whose selector is exactly <paramref name="selector"/> (comments cut off).</summary>
    public static string Declaration(string css, string selector, string property)
    {
        var start = css.IndexOf($"{selector} {{", StringComparison.Ordinal);
        Assert.True(start >= 0, selector);
        var block = css[start..css.IndexOf('}', start)];
        var found = System.Text.RegularExpressions.Regex.Match(block, $@"(?<=[\s{{;]){System.Text.RegularExpressions.Regex.Escape(property)}:");
        Assert.True(found.Success, $"{property} in {selector}");
        var from = found.Index;
        var value = block[(from + property.Length + 1)..block.IndexOf(';', from)];
        var comment = value.IndexOf("/*", StringComparison.Ordinal);
        return (comment >= 0 ? value[..comment] : value).Trim();
    }

    /// <summary>A colour as a rule gives it: a "#rrggbb", or a var(--name) read from the theme's variables in <paramref name="variables"/>.</summary>
    public static string Colour(string value, string variablesCss, string variablesBlock)
    {
        const string Var = "var(";
        return value.StartsWith(Var, StringComparison.Ordinal) ? Variable(variablesCss, variablesBlock, value[Var.Length..^1]) : value;
    }

    private static double Luminance(string hex)
    {
        Assert.Matches("^#[0-9a-fA-F]{6}$", hex);
        double Channel(int at)
        {
            var value = int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(1)) + (0.7152 * Channel(3)) + (0.0722 * Channel(5));
    }
}
