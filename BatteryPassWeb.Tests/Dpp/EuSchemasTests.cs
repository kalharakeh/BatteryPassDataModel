using System.Security.Cryptography;
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.EuView;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// The EU's schemas for the battery format 1.0.0, IND sub-group (decision 94, package R2, item 4), as the app embeds
/// them: the EU's own conforming examples pass, and examples changed to break one rule fail, so the validator reads the
/// schemas, their references and their formats right.
/// </summary>
public sealed class EuSchemasTests
{
    private static readonly EuSchemas Schemas = EuSchemas.Load();

    internal static JsonObject Example(string name) =>
        JsonNode.Parse(File.ReadAllText(DppTestFiles.RepoFile("web", "Dpp", "Schemas", "eu-batteries-1.0.0", "examples", name)))!.AsObject();

    [Theory]
    [InlineData(EuViewName.Pub, "pub-batteries-ind.json")]
    [InlineData(EuViewName.Res1, "res1-batteries-ind.json")]
    [InlineData(EuViewName.Res2, "res2-batteries-ind.json")]
    [InlineData(EuViewName.Res3, "res3-batteries-ind.json")]
    public void TheEusOwnIndExample_ShouldPassItsView(EuViewName view, string example)
    {
        Assert.Empty(Schemas.Check(view, Example(example)));
    }

    [Theory]
    [InlineData(EuViewName.Pub)]
    [InlineData(EuViewName.Res1)]
    [InlineData(EuViewName.Res2)]
    [InlineData(EuViewName.Res3)]
    public void TheEusCombinedIndExample_ShouldPassEveryView(EuViewName view)
    {
        Assert.Empty(Schemas.Check(view, Example("batteries-ind.json")));
    }

    [Fact]
    public void TheEusCombinedIndExample_ShouldPassTheCombinedCheck()
    {
        Assert.Empty(Schemas.CheckAll(Example("batteries-ind.json")));
    }

    [Theory]
    [InlineData(EuViewName.Res1, "res1-batteries-ind.json")]
    [InlineData(EuViewName.Res2, "res2-batteries-ind.json")]
    [InlineData(EuViewName.Res3, "res3-batteries-ind.json")]
    public void ARestrictedExample_ShouldFailThePublicView(EuViewName view, string example)
    {
        Assert.Empty(Schemas.Check(view, Example(example)));
        Assert.NotEmpty(Schemas.Check(EuViewName.Pub, Example(example)));
    }

    public static TheoryData<string, string, Action<JsonObject>> BrokenPublicExamples => new()
    {
        { "a required core value left out", "", passport => passport.Remove("contentSpecificationIds") },
        { "a required battery value left out", "", passport => passport.Remove("registrantIdentity") },
        { "a voltage without its temperature range", "/nominalVoltage", passport => passport["nominalVoltage"]!.AsObject().Remove("valueRange") },
        { "a key the schema doesn't know inside the manufacturing place", "/manufacturingPlace", passport => passport["manufacturingPlace"]!["street"] = "Calle 1" },
        { "a unit that isn't an address of the EU's list", "/batteryWeight/unit", passport => passport["batteryWeight"]!["unit"] = "kg" },
        { "a country in two letters", "/manufacturingPlace/manufacturingCountry", passport => passport["manufacturingPlace"]!["manufacturingCountry"] = "ES" },
        { "a model identifier without a batch number", "/batteryIdentification", passport => passport["batteryIdentification"]!.AsObject().Remove("batchNumber") },
        { "a text without a language", "/extinguishingAgent", passport => passport["extinguishingAgent"] = new JsonObject { ["english"] = "Water" } },
        { "a declaration without its address", "/euDeclarationOfConformity", passport => passport["euDeclarationOfConformity"]!.AsObject().Remove("url") },
        { "a declaration whose address isn't one", "/euDeclarationOfConformity/url", passport => passport["euDeclarationOfConformity"]!["url"] = "not an address" },
        { "a last update that isn't a date and time", "/lastUpdate", passport => passport["lastUpdate"] = "yesterday" },
        { "the warranty as a duration", "/commercialWarrantyPeriod", passport => passport["commercialWarrantyPeriod"] = "P24M" },
        { "an IND value of the wrong kind", "/expectedLifetimeCycles", passport => passport["expectedLifetimeCycles"] = 0 },
        { "a content specification of the wrong form", "/contentSpecificationIds/0", passport => passport["contentSpecificationIds"]![0] = "https://repository.product-passport.ec.europa.eu/core/releases/1.0.0" },
    };

    [Theory]
    [MemberData(nameof(BrokenPublicExamples))]
    public void ABrokenPublicExample_ShouldFail_AtThePlaceItBreaks(string what, string location, Action<JsonObject> breakIt)
    {
        ArgumentNullException.ThrowIfNull(breakIt);
        var passport = Example("pub-batteries-ind.json");
        breakIt(passport);

        var issues = Schemas.Check(EuViewName.Pub, passport);

        Assert.True(issues.Count > 0, what);
        Assert.Contains(issues, issue => issue.Location == location || (location.Length > 0 && issue.Location.StartsWith(location, StringComparison.Ordinal)));
    }

    [Fact]
    public void ABrokenRestrictedExample_ShouldFail()
    {
        var res1 = Example("res1-batteries-ind.json");
        res1.Remove("safetyMeasures");
        var res2 = Example("res2-batteries-ind.json");
        res2["complianceTestReportResults"]!["extra"] = "x";
        var res3 = Example("res3-batteries-ind.json");
        res3["batteryStatus"] = "re-used";

        Assert.NotEmpty(Schemas.Check(EuViewName.Res1, res1));
        Assert.NotEmpty(Schemas.Check(EuViewName.Res2, res2));
        Assert.NotEmpty(Schemas.Check(EuViewName.Res3, res3));
    }

    /// <summary>The copies are the EU's files byte for byte, as NOTICE.md lists them.</summary>
    [Fact]
    public void TheCopies_ShouldBeTheFilesNoticeMdLists()
    {
        var folder = Path.GetDirectoryName(DppTestFiles.RepoFile("web", "Dpp", "Schemas", "eu-batteries-1.0.0", "NOTICE.md"))!;
        var notice = File.ReadAllText(Path.Combine(folder, "NOTICE.md"));
        var listed = notice.Split('\n')
            .Select(line => line.Split("  ", 2))
            .Where(parts => parts.Length == 2 && parts[0].Length == 64)
            .ToDictionary(parts => parts[1].Trim(), parts => parts[0]);

        var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(path => !path.EndsWith("NOTICE.md", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(folder, path).Replace('\\', '/'))
            .ToArray();

        Assert.Equal(listed.Keys.Order(StringComparer.Ordinal), files.Order(StringComparer.Ordinal));
        foreach (var file in files)
        {
            Assert.Equal(listed[file], Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, file)))));
        }
    }

    /// <summary>Each embedded schema is registered under its own <c>$id</c>; the app reaches nothing over the network.</summary>
    [Fact]
    public void EverySchema_ShouldBeEmbedded_UnderItsOwnId()
    {
        Assert.Equal(10, EuSchemas.Ids.Count);
        Assert.All(EuSchemas.Ids, id => Assert.StartsWith("https://repository.product-passport.ec.europa.eu/", id, StringComparison.Ordinal));
        Assert.Contains("https://repository.product-passport.ec.europa.eu/product/batteries/1.0.0/subgroup/ind/schemas/pub-ind.schema.json", EuSchemas.Ids);
    }
}
