using System.Text.Json.Nodes;
using BatteryPassWeb.Configuration;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Forms;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;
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
/// Package E4 (W11), the editor as the browser gets it: the compiled Sites and operators view rendered by the app's own
/// Razor engine, for #7 saved through the real controller. The page shows the fixed start as text and posts a marker,
/// shows an odd stored value whole, and after a refusal or an "asks first" shows what was typed in the same way.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class ActorIdEditorRenderedTests(MongoFixture mongo)
{
    private const string OperatorId = "operator-test";
    private const string Full = "iso6523-actorid-upis::0060:778474481";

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

    private static AttributeDefinition Attribute => AttributeCatalog.ByNumber(7);

    private static string Name => AttributeFormsTests.Forms.For(Attribute).FieldName(AttributeFormsTests.Forms.For(Attribute).Inputs[0]);

    private static async Task<string> RenderAsync(SitesAndOperatorsPage page)
    {
        using var scope = Views.Value.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.Method = "GET";
        http.Request.Path = "/admin/sites-and-operators";
        var route = new RouteData();
        route.Values["controller"] = "ProductData";
        route.Values["action"] = "SitesAndOperators";
        var found = scope.ServiceProvider.GetRequiredService<IRazorViewEngine>().GetView(null, "/Views/ProductData/SitesAndOperators.cshtml", isMainPage: false);
        Assert.True(found.Success, "The Sites and operators view wasn't found");
        var data = new ViewDataDictionary<SitesAndOperatorsPage>(new EmptyModelMetadataProvider(), new ModelStateDictionary()) { Model = page };
        var temp = new TempDataDictionary(http, new NoTempDataKept());
        await using var writer = new StringWriter();
        await found.View.RenderAsync(new ViewContext(new ActionContext(http, route, new ActionDescriptor()), found.View, data, temp, writer, new HtmlHelperOptions()));
        return writer.ToString();
    }

    private static Task SetAsync(PublicationRig rig, string text) =>
        rig.Store.SetValuesAsync<EconomicOperator>(OperatorId, new Dictionary<string, AttributeValue>
        {
            [Attribute.Property] = new() { Value = JsonValue.Create(text), GeneratedAtUtc = rig.Clock.GetUtcNow().UtcDateTime, Source = "form", Who = "team@example.com" },
        });

    private static string RowOf(string html)
    {
        var at = html.IndexOf($"name=\"{Name}\"", StringComparison.Ordinal);
        Assert.True(at >= 0, "The #7 box isn't on the page");
        var start = html.LastIndexOf("<div class=\"bp-attr-row", at, StringComparison.Ordinal);
        return html[start..html.IndexOf("</div>\n    </div>", at, StringComparison.Ordinal)];
    }

    private static string Marker => $"<input type=\"hidden\" name=\"{IdentifierForms.ActorIdPrefixField(Name)}\" value=\"{IdentifierForms.ActorIdPrefix}\" />";

    [Fact]
    public async Task AStoredValue_ShouldShowAsTheFixedStartAndTheDigits_WithTheMarkerPosted()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await SetAsync(rig, Full);

        var row = RowOf(await RenderAsync(await PageTesting.Pages(rig).SitesAndOperatorsAsync(null, OperatorId)));

        Assert.Contains("<span class=\"bp-fixed-prefix-text\" id=\"prefix-economicOperatorId\">iso6523-actorid-upis::0060:</span>", row, StringComparison.Ordinal);
        Assert.Contains($"<input type=\"text\" name=\"{Name}\" value=\"778474481\"", row, StringComparison.Ordinal);
        Assert.DoesNotContain("inputmode", row, StringComparison.Ordinal);
        Assert.Contains(Marker, row, StringComparison.Ordinal);
        Assert.Contains(IdentifierForms.ActorIdHint, row, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("iso6523-actorid-upis::0060:")]
    [InlineData("iso6523-actorid-upis::0060: 778474481")]
    [InlineData("iso6523-actorid-upis::0060:778::474481")]
    [InlineData("778474481")]
    [InlineData("iso6523-actorid-upis::0088:5790000436149")]
    public async Task AnOddStoredValue_ShouldShowWhole_InOneBox_WithNoMarker(string stored)
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await SetAsync(rig, stored);

        var row = RowOf(await RenderAsync(await PageTesting.Pages(rig).SitesAndOperatorsAsync(null, OperatorId)));

        Assert.Contains($"name=\"{Name}\" value=\"{System.Net.WebUtility.HtmlEncode(stored)}\"", row, StringComparison.Ordinal);
        Assert.DoesNotContain("bp-fixed-prefix", row, StringComparison.Ordinal);
        Assert.DoesNotContain(IdentifierForms.ActorIdPrefixField(Name), row, StringComparison.Ordinal);
        Assert.Contains(IdentifierForms.ActorIdWholeHint, row, StringComparison.Ordinal); // no "the start is added for you" over a box that holds it all
        Assert.DoesNotContain(IdentifierForms.ActorIdHint, row, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABlankField_ShouldShowTheFixedStartAndAnEmptyBox()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var fresh = await PageTesting.Pages(rig).CreateOperatorAsync("team@example.com", "A new operator");

        var row = RowOf(await RenderAsync(await PageTesting.Pages(rig).SitesAndOperatorsAsync(null, fresh)));

        Assert.Contains("<span class=\"bp-fixed-prefix-text\"", row, StringComparison.Ordinal);
        Assert.Contains($"<input type=\"text\" name=\"{Name}\" value=\"\"", row, StringComparison.Ordinal);
        Assert.Contains(Marker, row, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AsksFirst_ShouldShowWhatWasTypedAgain_AsTheDigitsWithTheMarker()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        await SetAsync(rig, "iso6523-actorid-upis::0060:111111111");
        var stored = (await rig.Store.GetAsync<EconomicOperator>(OperatorId))!.Values;
        var form = PageTesting.ShownForm(TargetKind.Operator, stored);
        form[Name] = "778474481";
        form[IdentifierForms.ActorIdPrefixField(Name)] = IdentifierForms.ActorIdPrefix;
        form[ProductDataController.StampField] = PageTesting.Editor(rig).Stamp(TargetKind.Operator, stored, null);
        var controller = PageTesting.Controller(rig, form);

        var result = await controller.SaveOperator(OperatorId, confirmed: false, CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        var row = RowOf(await RenderAsync(Assert.IsType<SitesAndOperatorsPage>(view.Model)));
        Assert.Contains($"<input type=\"text\" name=\"{Name}\" value=\"778474481\"", row, StringComparison.Ordinal);
        Assert.Contains(Marker, row, StringComparison.Ordinal);
        Assert.Equal("iso6523-actorid-upis::0060:111111111", (await rig.Store.GetAsync<EconomicOperator>(OperatorId))!.Values[Attribute.Property].Value!.GetValue<string>()); // nothing saved yet

        var confirmed = await PageTesting.Controller(rig, form).SaveOperator(OperatorId, confirmed: true, CancellationToken.None);

        Assert.IsType<RedirectResult>(confirmed);
        Assert.Equal(Full, (await rig.Store.GetAsync<EconomicOperator>(OperatorId))!.Values[Attribute.Property].Value!.GetValue<string>());
    }

    [Fact]
    public async Task ASaveWhereAnotherValueIsRefused_ShouldShowWhatWasTypedInIdAgain_AsTheDigitsWithTheMarker()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await SetAsync(rig, "iso6523-actorid-upis::0060:111111111");
        var stored = (await rig.Store.GetAsync<EconomicOperator>(OperatorId))!.Values;
        var form = PageTesting.ShownForm(TargetKind.Operator, stored);
        form[Name] = "778474481";
        form[IdentifierForms.ActorIdPrefixField(Name)] = IdentifierForms.ActorIdPrefix;
        var other = AttributeFormsTests.Forms.For(AttributeCatalog.ByNumber(14));
        Assert.Contains(other.Inputs, input => input.Required);
        foreach (var input in other.Inputs)
        {
            form[other.FieldName(input)] = input == other.Inputs[0] ? "Only the first part" : string.Empty; // a group with its required parts missing: refused by the save
        }

        form[ProductDataController.StampField] = PageTesting.Editor(rig).Stamp(TargetKind.Operator, stored, null);

        var result = await PageTesting.Controller(rig, form).SaveOperator(OperatorId, confirmed: false, CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        var row = RowOf(await RenderAsync(Assert.IsType<SitesAndOperatorsPage>(view.Model)));
        Assert.Contains($"<input type=\"text\" name=\"{Name}\" value=\"778474481\"", row, StringComparison.Ordinal); // not lost, not doubled
        Assert.Contains(Marker, row, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePostedPageWithTheNumberOnly_ShouldSaveTheWholeString_ThroughTheController()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await SetAsync(rig, "iso6523-actorid-upis::0060:111111111");
        var stored = (await rig.Store.GetAsync<EconomicOperator>(OperatorId))!.Values;
        var form = PageTesting.ShownForm(TargetKind.Operator, stored);
        form[Name] = "778474481";
        form[IdentifierForms.ActorIdPrefixField(Name)] = IdentifierForms.ActorIdPrefix;
        form[ProductDataController.StampField] = PageTesting.Editor(rig).Stamp(TargetKind.Operator, stored, null);

        var result = await PageTesting.Controller(rig, form).SaveOperator(OperatorId, confirmed: false, CancellationToken.None);

        Assert.IsType<RedirectResult>(result);
        Assert.Equal(Full, (await rig.Store.GetAsync<EconomicOperator>(OperatorId))!.Values[Attribute.Property].Value!.GetValue<string>());
    }
}
