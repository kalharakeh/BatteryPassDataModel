namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// W2, P13 (the manager's walk-through of v3.22): in dark mode the team's battery page showed the model's picture on a
/// light grey box, while the public page stands it on a dark glow. Both now use the public page's dark glow.
/// </summary>
public sealed class BatteryPictureDarkModeTests
{
    private const string DarkGlow = "radial-gradient(ellipse at 50% 60%, #1f2a3a 0%, transparent 70%)";

    [Fact]
    public void TheTeamsBatteryPicture_ShouldStandOnThePublicPagesDarkGlow()
    {
        Assert.Contains($"[data-theme=\"dark\"] .bp-hero-compact .bp-hero-picture {{ background: {DarkGlow}; }}", ContrastRatio.Css("bp-status.css"), StringComparison.Ordinal);

        var css = ContrastRatio.Css("bp-product-data.css");
        Assert.Contains($"[data-theme=\"dark\"] .bp-bh-picture {{\n  background: {DarkGlow};\n}}", css, StringComparison.Ordinal);
        Assert.DoesNotContain("background: #e9eef5;", css, StringComparison.Ordinal);
    }
}
