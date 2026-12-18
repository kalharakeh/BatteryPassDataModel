namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package E2, W11: the upload section starts with one plain line, as most batteries never need it, and no longer speaks
/// of "the app's upload format".
/// </summary>
public sealed class UploadCardWordsTests
{
    [Fact]
    public void TheUploadCard_ShouldSayFirstThatMostBatteriesNeverNeedIt()
    {
        var card = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Batteries", "_UploadCard.cshtml"));

        Assert.Contains("<strong>Most batteries never need this:</strong> their battery system sends the values itself.", card, StringComparison.Ordinal);
        Assert.DoesNotContain("the app's upload format", card, StringComparison.Ordinal);
        Assert.True(card.IndexOf("Most batteries never need this", StringComparison.Ordinal) < card.IndexOf("To load values by hand", StringComparison.Ordinal));
    }
}
