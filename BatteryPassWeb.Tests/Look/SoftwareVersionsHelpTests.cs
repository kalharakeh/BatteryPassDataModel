using System.Net;
using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Look;

/// <summary>Package SVS (decision 127): the Help names software versions only while DPP_SOFTWARE_VERSIONS is on. Off, the
/// team's Help and the API reference read as they did before SV1; on, they keep SV1's lines.</summary>
[Collection(MongoCollection.Name)]
public sealed class SoftwareVersionsHelpTests(MongoFixture mongo)
{
    private const string Team = "team@example.test|Team Person|admin";

    private static readonly string[] GuideLines =
    [
        "The export says which software the battery runs",
        "Choose the battery's software version; when the model has only one, it is already chosen.",
        "<dt>Software versions</dt>",
        "Each model has one or more software versions",
        "The Models sheet's Performance and durability rows are no longer loaded",
    ];

    [Theory]
    [InlineData(null, false)]
    [InlineData("off", false)]
    [InlineData("on", true)]
    public async Task TheHelp_ShouldNameSoftwareVersions_OnlyWhileTheyAreOn(string? setting, bool shown)
    {
        await using var site = await ShellSite.StartAsync(mongo.NewContext(), softwareVersions: setting);

        var (guideStatus, guide, _) = await site.GetAsync("/help", claims: Team);
        var (apiStatus, api, _) = await site.GetAsync("/help/api", claims: Team);

        Assert.Equal(HttpStatusCode.OK, guideStatus);
        Assert.Equal(HttpStatusCode.OK, apiStatus);
        foreach (var line in GuideLines)
        {
            Assert.Equal(shown, guide.Contains(line, StringComparison.Ordinal));
        }

        Assert.Equal(shown, guide.Contains("oftware version", StringComparison.Ordinal));
        Assert.Equal(shown, api.Contains("<code>softwareVersion</code>", StringComparison.Ordinal));

        // The lines around them stay as they are in both positions.
        Assert.Contains("A marked or earlier passport takes no file.", guide, StringComparison.Ordinal);
        Assert.Equal(!shown, guide.Contains("A marked or earlier passport takes no file.</p>", StringComparison.Ordinal));
        Assert.Contains("<dt>Site, country and batch label</dt>", guide, StringComparison.Ordinal);
        Assert.Contains("<dt>Not in the workbook</dt>", guide, StringComparison.Ordinal);
        Assert.Contains("<code>warrantyPeriod</code> (#19) are optional.", api, StringComparison.Ordinal);
    }
}
