using System.Net;
using System.Text.RegularExpressions;
using BatteryPassWeb.Dpp.Demo;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Tests.Demo;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.Extensions.DependencyInjection;

namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// W2, P2 (the manager's walk-through of v3.22): the API reference linked to <c>…/batteries/{the full battery ID}/paths</c>.
/// The ID is a web address, so unencoded its slashes split the address and it answered 404; and the API needs a token, so
/// a link can't open it anyway. The example is now text, with the ID encoded as the API takes it, and the request
/// workbench encodes the ID in the path it builds (but not in a request body, where the ID is a value).
/// </summary>
[Collection(MongoCollection.Name)]
public sealed partial class HelpApiExampleAddressesTests(MongoFixture mongo)
{
    [GeneratedRegex("href=\"([^\"]*/api/external/[^\"]*)\"")]
    private static partial Regex ApiLink();

    [Fact]
    public async Task TheApiHelp_ShouldLinkToNoApiAddress_AndShowThePathsExampleEncoded()
    {
        await using var site = await ShellSite.StartAsync(mongo.NewContext(), dunsIds: true);
        await site.Services.GetRequiredService<DemoDataService>().ResetAsync(DemoRig.Who);
        var example = await site.Services.GetRequiredService<BatteryPages>().ExampleBatteryIdAsync();
        Assert.StartsWith("https://", example, StringComparison.Ordinal); // a web-form ID: the case that broke

        var (status, body, _) = await site.GetAsync("/help/api");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Empty(ApiLink().Matches(body).Select(match => match.Groups[1].Value));
        var encoded = Uri.EscapeDataString(example);
        Assert.Contains($"<code>/api/external/v1/batteries/{encoded}/paths</code>", body, StringComparison.Ordinal);
        Assert.Contains($"id=\"tester-path\" value=\"/api/external/v1/batteries/{encoded}\"", body, StringComparison.Ordinal);
        Assert.DoesNotContain($"/batteries/{example}", body, StringComparison.Ordinal);
    }

    [Fact]
    public void TheWorkbench_ShouldEncodeTheIdInThePath_AndKeepItAsItIsInTheBody()
    {
        var markup = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Help", "Index.cshtml")).Replace("\r\n", "\n", StringComparison.Ordinal);

        Assert.Contains("replaceAll('{batteryId}', encodeURIComponent(context.batteryId))", markup, StringComparison.Ordinal);
        Assert.Contains("pathEl.value = resolveTemplatePath(template.pathTemplate, getWorkbenchContext());", markup, StringComparison.Ordinal);
        Assert.Contains("bodyEl.value = resolveTemplateBody(template.body, getWorkbenchContext());", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("openSupportedValues", markup, StringComparison.Ordinal);
    }
}
