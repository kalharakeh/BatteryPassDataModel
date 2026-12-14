using System.Text.RegularExpressions;
using BatteryPassWeb.Configuration;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Pages;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 139 (package G3), the family page as the browser gets it: the compiled Family view rendered by the app's
/// own Razor view engine (without the site's layout), for a request with ?model= and ?section=, so the tests see which
/// section the server opens, where the messages go and which menu entry is marked, as a page without JavaScript shows them.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class FamilyPageRenderedTests(MongoFixture mongo)
{
    private static readonly string[] AllSections = ["family", "models", "values", "questions", "modules", "versions", "batches"];

    private static readonly Lazy<IServiceProvider> Views = new(() =>
    {
        var web = Path.GetDirectoryName(DppTestFiles.RepoFile("web", "BatteryPassWeb.csproj"))!;
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(ProductDataController).Assembly.GetName().Name,
            ContentRootPath = web,
            EnvironmentName = "Development",
        });
        builder.Services.AddControllersWithViews();
        builder.Services.Configure<BatteryPassOptions>(_ => { });
        return builder.Build().Services;
    });

    private static async Task<string> RenderAsync(FamilyPage page, string query, Action<ITempDataDictionary>? tempData = null, Action<ViewDataDictionary>? viewData = null)
    {
        using var scope = Views.Value.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.Method = "GET";
        http.Request.Path = ProductDataPages.FamilyHref(page.Family.Id);
        http.Request.QueryString = new QueryString(query);
        var route = new RouteData();
        route.Values["controller"] = "ProductData";
        route.Values["action"] = "Family";
        var context = new ActionContext(http, route, new ActionDescriptor());
        var found = scope.ServiceProvider.GetRequiredService<IRazorViewEngine>().GetView(null, "/Views/ProductData/Family.cshtml", isMainPage: false);
        Assert.True(found.Success, "The Family view wasn't found");

        var data = new ViewDataDictionary<FamilyPage>(new EmptyModelMetadataProvider(), new ModelStateDictionary()) { Model = page };
        viewData?.Invoke(data);
        var temp = new TempDataDictionary(http, new NoTempDataKept());
        tempData?.Invoke(temp);
        await using var writer = new StringWriter();
        await found.View.RenderAsync(new ViewContext(context, found.View, data, temp, writer, new HtmlHelperOptions()));
        return writer.ToString();
    }

    /// <summary>The sections the page sends visible: each data-section block without a hidden attribute.</summary>
    private static string[] Shown(string html) =>
        Regex.Matches(html, "<div data-section=\"(?<id>[a-z]+)\"(?<hidden> hidden=\"hidden\")?>")
            .Where(match => !match.Groups["hidden"].Success)
            .Select(match => match.Groups["id"].Value)
            .ToArray();

    private static string Block(string html, string section)
    {
        var start = html.IndexOf($"<div data-section=\"{section}\"", StringComparison.Ordinal);
        Assert.True(start >= 0, $"No {section} block");
        var next = html.IndexOf("<div data-section=\"", start + 1, StringComparison.Ordinal);
        return html[start..(next < 0 ? html.Length : next)];
    }

    private static string Menu(string html) =>
        Regex.Match(html, "<nav class=\"bp-edit-nav\" aria-label=\"Family sections\".*?</nav>", RegexOptions.Singleline).Value;

    [Theory]
    [InlineData("", "models")] // a family opened without a model
    [InlineData("?model=model-test", "values")]
    [InlineData("?model=model-test&section=questions", "questions")]
    [InlineData("?model=model-test&section=modules", "modules")]
    [InlineData("?model=model-test&section=versions", "versions")]
    [InlineData("?model=model-test&section=batches", "batches")]
    [InlineData("?section=family", "family")]
    [InlineData("?model=model-test&section=nonsense", "values")]
    [InlineData("?model=no-such-model", "models")]
    [InlineData("?model=no-such-model&section=values", "models")] // an unknown model opens Models, with or without a section
    [InlineData("?model=no-such-model&section=family", "family")]
    public async Task TheServer_ShouldSendOnlyTheOpenSectionVisible_AndMarkItsMenuEntry(string query, string open)
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var model = Regex.Match(query, "model=([^&]+)") is { Success: true } asked ? asked.Groups[1].Value : null;
        var page = (await PageTesting.Pages(rig).FamilyAsync("family-test", model))!;

        var html = await RenderAsync(page, query);

        Assert.Equal([open], Shown(html));
        var menu = Menu(html);
        var current = Assert.Single(Regex.Matches(menu, "<a href=\"(?<href>[^\"]*)\" class=\"bp-edit-nav-button is-active\" aria-current=\"page\" data-section-link=\"(?<id>[a-z]+)\">"));
        Assert.Equal(open, current.Groups["id"].Value);
        Assert.Single(Regex.Matches(html[html.IndexOf("<div class=\"bp-bpage\">", StringComparison.Ordinal)..], "aria-current=\"page\"")); // the menu entry only, not the model card
        Assert.Contains($"<option value=\"{open}\" selected=\"selected\">", html, StringComparison.Ordinal); // the phone's picker
    }

    [Fact]
    public async Task TheMenusEntries_ShouldBeLinksToTheirSection_ForTheModelShown()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var page = (await PageTesting.Pages(rig).FamilyAsync("family-test", "model-test"))!;

        var html = await RenderAsync(page, "?model=model-test");

        var links = Regex.Matches(Menu(html), "<a href=\"(?<href>[^\"]*)\" class=\"bp-edit-nav-button[^\"]*\"[^>]*data-section-link=\"(?<id>[a-z]+)\">")
            .ToDictionary(match => match.Groups["id"].Value, match => match.Groups["href"].Value);
        Assert.Equal(AllSections, links.Keys);
        Assert.All(links, link => Assert.Equal($"/admin/families/family-test?model=model-test&amp;section={link.Key}", link.Value));
        Assert.Contains("<input type=\"hidden\" name=\"model\" value=\"model-test\" />", html, StringComparison.Ordinal);
        Assert.Contains("<noscript><button type=\"submit\"", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("family", "?section=family")]
    [InlineData("models", "?section=models")]
    [InlineData("questions", "?model=model-test&section=questions")]
    [InlineData("modules", "?model=model-test&section=modules")]
    [InlineData("batches", "?model=model-test&section=batches")]
    public async Task AFormsMessage_ShouldShowOnce_InsideItsSection(string section, string query)
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var page = (await PageTesting.Pages(rig).FamilyAsync("family-test", query.Contains("model=", StringComparison.Ordinal) ? "model-test" : null))!;

        var html = await RenderAsync(page, query, temp => temp[ProductDataController.ErrorKey] = "Something to say here.");

        Assert.Single(Regex.Matches(html, "Something to say here."));
        Assert.Contains("Something to say here.", Block(html, section), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASaveShownAgain_ShouldOpenAtPassportValues_WithTheEditorsMessage()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var page = (await PageTesting.Pages(rig).FamilyAsync("family-test", "model-test"))!;

        // The refused save is shown again at POST /admin/models/{id}: no query, the section comes from the controller.
        var html = await RenderAsync(page, string.Empty, viewData: data =>
        {
            data[FamilySections.SectionKey] = FamilySections.Values;
            data[ProductDataController.EditorErrorKey] = "1 value not saved; it's marked below.";
        });

        Assert.Equal(["values"], Shown(html));
        Assert.Contains("1 value not saved", Block(html, "values"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheQuestionsThatAskFirst_ShouldShowInThreeQuestions_WithACancelBackToIt()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var page = (await PageTesting.Pages(rig).FamilyAsync("family-test", "model-test"))!;

        var html = await RenderAsync(page, "?model=model-test&section=questions", temp =>
        {
            temp[ProductDataController.PendingAnswersKey] = "model-test|warranty=yes|cycling=|cadmiumOrLead=";
            temp[ProductDataController.PendingAffectedKey] = 1;
        });

        var questions = Block(html, "questions");
        Assert.Contains("Save the answers anyway", questions, StringComparison.Ordinal);
        Assert.Contains("<a href=\"/admin/families/family-test?model=model-test&amp;section=questions\" class=\"ms-2\">Cancel</a>", questions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFamilyWithoutModels_ShouldShowOnlyTheFamilyGroup()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var pages = PageTesting.Pages(rig);
        var familyId = await pages.CreateFamilyAsync("team@example.com", "Empty family");

        var html = await RenderAsync((await pages.FamilyAsync(familyId, null))!, string.Empty);

        Assert.Equal(["models"], Shown(html));
        Assert.Equal(["family", "models"], Regex.Matches(Menu(html), "data-section-link=\"([a-z]+)\"").Select(match => match.Groups[1].Value));
        Assert.DoesNotContain("Other models", html, StringComparison.Ordinal);
    }
}
