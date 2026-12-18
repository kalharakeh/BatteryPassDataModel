using System.Net;
using System.Text.RegularExpressions;
using BatteryPassWeb.Dpp.Demo;
using BatteryPassWeb.Tests.Demo;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.Extensions.DependencyInjection;

namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// Package PS (decision 138, the owner's point of 3 Dec): one search box on the editing pages of a model, a batch, a site,
/// an operator and a battery. The box finds a value by its number, its name or what is in it; it works in the browser only
/// (the script is <c>bp-editor-search.js</c>, the check of what it does is the Playwright script in the package folder).
/// Here: the box and its label are on each of the five editors, nowhere else, and they cost a save nothing.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class EditorSearchBoxTests(MongoFixture mongo)
{
    private static readonly string[] OtherPages =
    [
        "/admin/start",
        "/admin/families",
        "/admin/batteries",
        "/admin/batteries/new",
        "/admin/sites-and-operators",
    ];

    private static string Text(params string[] parts) => File.ReadAllText(DppTestFiles.RepoFile(parts)).Replace("\r\n", "\n", StringComparison.Ordinal);

    private async Task<(ShellSite Site, Dictionary<string, string> Editors)> StartAsync()
    {
        var site = await ShellSite.StartAsync(mongo.NewContext());
        await site.Services.GetRequiredService<DemoDataService>().ResetAsync(DemoRig.Who);
        await ToDoPageViewTests.AddTeamAsync(site);

        var families = await site.GetAsync("/admin/families", ToDoPageViewTests.Team);
        var family = Regex.Match(families.Body, "href=\"(/admin/families/[^\"?#]+)\"").Groups[1].Value;
        var model = await site.GetAsync(WebUtility.HtmlDecode(family), ToDoPageViewTests.Team);
        var batch = Regex.Match(model.Body, "href=\"(/admin/batches/[^\"?#]+)").Groups[1].Value;
        var places = await site.GetAsync("/admin/sites-and-operators", ToDoPageViewTests.Team);
        var siteEditor = Regex.Match(places.Body, "href=\"(/admin/sites-and-operators\\?site=[^\"#]+)#editor").Groups[1].Value;
        var operatorEditor = Regex.Match(places.Body, "href=\"(/admin/sites-and-operators\\?operator=[^\"#]+)#editor").Groups[1].Value;
        var batteries = await site.GetAsync("/admin/batteries", ToDoPageViewTests.Team);
        var battery = Regex.Match(batteries.Body, "href=\"(/admin/batteries/pack-[^\"?#]+)\"").Groups[1].Value;

        Assert.NotEmpty(family);
        Assert.NotEmpty(batch);
        Assert.NotEmpty(siteEditor);
        Assert.NotEmpty(operatorEditor);
        Assert.NotEmpty(battery);
        var editors = new Dictionary<string, string>
        {
            ["model"] = family,
            ["batch"] = batch,
            ["site"] = WebUtility.HtmlDecode(siteEditor),
            ["operator"] = WebUtility.HtmlDecode(operatorEditor),
            ["battery"] = battery + "?section=values",
        };
        return (site, editors);
    }

    [Theory]
    [InlineData("model")]
    [InlineData("batch")]
    [InlineData("site")]
    [InlineData("operator")]
    [InlineData("battery")]
    public async Task EachOfTheFiveEditors_ShouldHaveTheSearchBoxWithItsLabel(string editor)
    {
        var (site, editors) = await StartAsync();
        await using var shell = site;

        var (status, body, _) = await site.GetAsync(editors[editor], ToDoPageViewTests.Team);

        Assert.Equal(HttpStatusCode.OK, status);
        body = WebUtility.HtmlDecode(body);
        Assert.Single(Regex.Matches(body, "data-editor-search(?![-\\w])"));
        Assert.Matches("<label for=\"editor-search-input\">Search these values</label>", body);
        Assert.Matches("<input type=\"search\" id=\"editor-search-input\"[^>]*data-editor-search-input", body);
        Assert.Contains("<script src=\"/js/bp-editor-search.js", body, StringComparison.Ordinal);
        Assert.Contains("href=\"/css/bp-editor-search.css", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheBox_ShouldStartHidden_BeLiveForReaders_AndStayOutOfTheForm()
    {
        var (site, editors) = await StartAsync();
        await using var shell = site;

        var (_, body, _) = await site.GetAsync(editors["model"], ToDoPageViewTests.Team);
        body = WebUtility.HtmlDecode(body);

        // Without JavaScript the page is as today, with no box: it starts hidden and the script shows it.
        Assert.Matches("<div class=\"bp-editor-search[^\"]*\" data-editor-search hidden>", body);
        // The count is announced politely, and the line exists from the start so that a reader hears it change.
        Assert.Matches("<p class=\"bp-editor-search-count\" role=\"status\" aria-live=\"polite\"[^>]*data-editor-search-count></p>", body);
        // The box has no name and sits outside the form: a save never sends it, and typing in it is not an edit.
        var input = Regex.Match(body, "<input type=\"search\" id=\"editor-search-input\"[^>]*>").Value;
        Assert.DoesNotContain(" name=", input, StringComparison.Ordinal);
        Assert.True(body.IndexOf("data-editor-search-input", StringComparison.Ordinal) < body.IndexOf("id=\"record-editor\"", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("model", false)]
    [InlineData("batch", false)]
    [InlineData("site", true)]
    [InlineData("operator", true)]
    [InlineData("battery", true)]
    public async Task ASmallRecordsBox_ShouldBeTheCompactOne(string editor, bool compact)
    {
        var (site, editors) = await StartAsync();
        await using var shell = site;

        var (_, body, _) = await site.GetAsync(editors[editor], ToDoPageViewTests.Team);

        Assert.Equal(compact, body.Contains("<div class=\"bp-editor-search is-compact\" data-editor-search hidden>", StringComparison.Ordinal));
    }

    [Fact]
    public void ACodeLabel_ShouldMatchAsANumber_InAnyCapitals()
    {
        var script = Text("web", "wwwroot", "js", "bp-editor-search.js");

        // "E8" and "#E8" find the value labelled E8, as "#45" and "45" find #45: the label is compared in lower case.
        Assert.Contains(".trim().replace(/^#/, '').toLowerCase()", script, StringComparison.Ordinal);
        Assert.Contains("input.value.toLowerCase().split", script, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/admin/start")]
    [InlineData("/admin/families")]
    [InlineData("/admin/batteries")]
    [InlineData("/admin/batteries/new")]
    [InlineData("/admin/sites-and-operators")]
    public async Task OtherPages_ShouldHaveNoSearchBox(string page)
    {
        Assert.Contains(page, OtherPages);
        var (site, _) = await StartAsync();
        await using var shell = site;

        var (status, body, _) = await site.GetAsync(page, ToDoPageViewTests.Team);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain("data-editor-search", body, StringComparison.Ordinal);
        Assert.DoesNotContain("bp-editor-search", body, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSoftwareVersionEditor_ShouldNotGetTheBox_AsItIsNotOneOfTheFive()
    {
        var partial = Text("web", "Views", "ProductData", "_RecordEditor.cshtml");

        Assert.Equal(2, Regex.Matches(partial, "Model\\.Kind is TargetKind\\.Model or TargetKind\\.Batch or TargetKind\\.Site or TargetKind\\.Operator or TargetKind\\.Pack").Count);
        Assert.DoesNotContain("TargetKind.Version or", partial[partial.IndexOf("data-editor-search", StringComparison.Ordinal)..], StringComparison.Ordinal);
    }

    [Fact]
    public void TheScript_ShouldOnlyChangeWhatIsShown_NeverWhatTheFormHolds()
    {
        var script = Text("web", "wwwroot", "js", "bp-editor-search.js");

        // Rows are put away with a class, never removed, emptied or disabled, so a hidden value is still posted.
        Assert.Contains("row.classList.toggle('is-search-miss', !hit);", script, StringComparison.Ordinal);
        Assert.DoesNotContain(".remove()", script.Replace("part.remove()", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain(".disabled", script, StringComparison.Ordinal);
        Assert.DoesNotContain(".value = ''", script.Replace("input.value = '';", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("requestSubmit", script, StringComparison.Ordinal);
        Assert.DoesNotContain("form.submit", script, StringComparison.Ordinal);
        // Esc empties the box first.
        Assert.Contains("event.key === 'Escape'", script, StringComparison.Ordinal);
        // A "#" word is a number only, so that "#4" does not find "#45".
        Assert.Contains("known.number === word.slice(1)", script, StringComparison.Ordinal);
    }

    [Fact]
    public void TheStyles_ShouldPutAwayWithDisplayNone_AndFillThePhoneWidth()
    {
        var css = Text("web", "wwwroot", "css", "bp-editor-search.css");

        Assert.Contains(".bp-edit-form .bp-attr-row.is-search-miss", css, StringComparison.Ordinal);
        Assert.Contains("display: none !important;", css, StringComparison.Ordinal);
        Assert.Matches("@media \\(max-width: 640px\\) \\{\\n  \\.bp-editor-card \\.bp-editor-search,\\n  \\.bp-editor-card \\.bp-editor-search\\.is-compact \\{\\n    flex: 1 1 100%;\\n    max-width: none;", css);
    }
}
