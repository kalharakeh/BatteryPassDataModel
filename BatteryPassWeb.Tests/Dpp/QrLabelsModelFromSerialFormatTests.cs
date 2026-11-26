using System.Net;
using System.Text.RegularExpressions;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Tests.Look;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 96: a real ID released for any model is still labelled with its model where the serial number tells it: the
/// one model whose serial number format (decision 81) fits. Where none fits, or several do, the label names no model and
/// the table and the export say "Any model".
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class QrLabelsModelFromSerialFormatTests(MongoFixture mongo)
{
    private const string Team = "team@example.test|Team|admin";
    private const string Base = "https://www.sib-scania-eubp.eu";

    private static BatteryModel Model(string name, string? format, bool demo = false) =>
        new() { Id = "model-" + name, FamilyId = "family-core", Name = name, SerialFormat = format, IsDemo = demo };

    private static BatteryModel[] TheOwners() =>
        [Model("Core800s", "VPC8C05s-#####"), Model("Core800", "VPC8C05-#####"), Model("Core700", "VPC7C05-#####"), Model("Without a format", null)];

    private static ReleasedBatteryId Id(string serial, string? model = null, bool test = false) => new()
    {
        Id = IdentifierForms.Clean(serial),
        SerialNumber = serial,
        Identifier = $"{Base}/25S/UN778474481-{(test ? "TEST-" : null)}{serial}",
        ReleaseId = "rel-1",
        Reference = "PO any model",
        ModelId = model,
        Status = ReleasedIdStatuses.Available,
        ReleasedBy = "team@example.test",
        ReleasedAtUtc = new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc),
        IsDemo = test,
    };

    /// <summary>What the labels, their table and the release's export each name as every serial number's model.</summary>
    private async Task<Dictionary<string, (string? Label, string? Table, string Export)>> NamedAsync(BatteryModel[] models, params ReleasedBatteryId[] ids)
    {
        await using var site = await ShellSite.StartAsync(mongo.NewContext());
        var store = site.Services.GetRequiredService<DppStore>();
        foreach (var model in models)
        {
            await store.InsertAsync(model);
        }

        await store.ReleasedIds.InsertManyAsync(ids);
        var (status, page, _) = await site.GetAsync("/admin/battery-ids/labels?release=rel-1&voided=true", claims: Team);
        Assert.Equal(HttpStatusCode.OK, status);
        var labels = Regex.Matches(page, "<article class=\"bp-label\">(.*?)</article>", RegexOptions.Singleline).Select(article => article.Groups[1].Value)
            .ToDictionary(
                label => Regex.Match(label, "<div class=\"bp-label-serial\">(.*?)</div>").Groups[1].Value,
                label => Regex.Match(label, "<div class=\"bp-label-model\">(.*?)</div>") is { Success: true } named ? named.Groups[1].Value : null);
        var table = Regex.Matches(page, "<tr><td>(.*?)</td><td>(.*?)</td>").ToDictionary(row => row.Groups[1].Value, row => row.Groups[2].Value);
        var controller = new BatteryIdsController(site.Services.GetRequiredService<BatteryIdPool>(), store);
        var file = Assert.IsType<FileContentResult>(await controller.Export(null, "rel-1", null, null, false, true, CancellationToken.None));
        return XlsxPictures.Read(file.FileContents).Rows.Where(row => row.Key > 1).ToDictionary(
            row => row.Value["A"],
            row => (labels.GetValueOrDefault(row.Value["A"]), table.GetValueOrDefault(row.Value["A"]), row.Value["D"]));
    }

    private static (string?, string?, string) Named(string model) => (model, model, model);

    private static (string?, string?, string) AnyModel => (null, "Any model", "Any model");

    [Fact]
    public async Task TheSerialNumbersOf24Nov_ShouldEachNameTheOneModelTheirSerialFits()
    {
        string[] serials = ["VPC8C05s-00002", "VPC8C05-02492", "VPC8C05s-00059", "VPC8C05s-00060", "VPC8C05s-00061", "VPC7C05-01119", "VPC7C05-01120", "VPC8C05-04437", "VPC8C05-04438"];

        var named = await NamedAsync(TheOwners(), serials.Select(serial => Id(serial)).ToArray());

        Assert.Equal(9, named.Count);
        foreach (var serial in serials)
        {
            var model = serial.StartsWith("VPC8C05s-", StringComparison.Ordinal) ? "Core800s" : serial.StartsWith("VPC8C05-", StringComparison.Ordinal) ? "Core800" : "Core700";
            Assert.Equal(Named(model), named[serial]);
        }
    }

    [Fact]
    public async Task TheSmallS_ShouldNotMatchCore800()
    {
        var named = await NamedAsync([Model("Core800", "VPC8C05-#####")], Id("VPC8C05s-00002"), Id("VPC8C05-02492"));

        Assert.Equal(AnyModel, named["VPC8C05s-00002"]);
        Assert.Equal(Named("Core800"), named["VPC8C05-02492"]);
    }

    [Fact]
    public async Task ASerialNumberNoFormatFits_OrSeveralDo_ShouldStayAnyModel()
    {
        var named = await NamedAsync(
            [Model("Core800", "VPC8C05-#####"), Model("Core800 second", "VPC8C05-#####"), Model("Without a format", null)],
            Id("VPC8C05-02492"),
            Id("LBL-0001"));

        Assert.Equal(AnyModel, named["VPC8C05-02492"]);
        Assert.Equal(AnyModel, named["LBL-0001"]);
    }

    [Fact]
    public async Task AReleaseForAModel_ShouldKeepIt_WhateverTheSerialNumberFits()
    {
        var named = await NamedAsync(TheOwners(), Id("VPC8C05-02492", model: "model-Core700"));

        Assert.Equal(Named("Core700"), named["VPC8C05-02492"]);
    }

    [Fact]
    public async Task ADemoModelsFormat_ShouldNotCount_ForARealId()
    {
        var named = await NamedAsync(
            [Model("Core800", "VPC8C05-#####"), Model("Demo copy", "VPC8C05-#####", demo: true), Model("Demo only", "DEMO-####", demo: true)],
            Id("VPC8C05-02492"),
            Id("DEMO-0001"));

        Assert.Equal(Named("Core800"), named["VPC8C05-02492"]);
        Assert.Equal(AnyModel, named["DEMO-0001"]);
    }

    [Fact]
    public async Task ATestId_ShouldStayAnyModel_AsTheFormatsDoNotApplyToIt()
    {
        var named = await NamedAsync(TheOwners(), Id("VPC8C05-02492", test: true));

        Assert.Equal("Any model", named["VPC8C05-02492"].Export); // it has no label
    }
}
