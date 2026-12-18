using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.EuView;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// The EU view's field table (decision 94, package R2) against the app's catalogue and the EU's copied files: each field
/// draws on attributes of its own access level, is a field of its view's schema, every required field is there, and every
/// code-list address the view can send is an entry of the EU's lists.
/// </summary>
public sealed partial class EuFieldsTests
{
    private static readonly Dictionary<EuViewName, Audience> Levels = new()
    {
        [EuViewName.Pub] = Audience.Public,
        [EuViewName.Res1] = Audience.Shared,
        [EuViewName.Res2] = Audience.Authorities,
        [EuViewName.Res3] = Audience.Purchaser,
    };

    /// <summary>The schema files each view's IND schema is made of.</summary>
    private static readonly Dictionary<EuViewName, string[]> ViewFiles = new()
    {
        [EuViewName.Pub] = ["core.schema.json", "pub-batteries.schema.json", "pub-ind.schema.json"],
        [EuViewName.Res1] = ["res1-batteries.schema.json", "res1-ind.schema.json"],
        [EuViewName.Res2] = ["res2-batteries.schema.json", "res2-ind.schema.json"],
        [EuViewName.Res3] = ["res3-batteries.schema.json", "res3-ind.schema.json"],
    };

    internal static JsonObject SchemaFile(string name) =>
        JsonNode.Parse(File.ReadAllText(DppTestFiles.RepoFile("web", "Dpp", "Schemas", "eu-batteries-1.0.0", name)))!.AsObject();

    private static IEnumerable<string> Names(EuViewName view, string part) =>
        ViewFiles[view].SelectMany(file => SchemaFile(file)[part] switch
        {
            JsonObject properties => properties.Select(pair => pair.Key),
            JsonArray required => required.Select(name => name!.GetValue<string>()),
            _ => [],
        });

    /// <summary>
    /// The exceptions: RES3's rated capacity repeats the public #57 for the battery's own data, and the model's power,
    /// internal resistance, round trip efficiency and lifetime in cycles (#67, #78, #71, #82) are sent there for an original
    /// battery; each is only filled for a reader who sees that data.
    /// </summary>
    [Fact]
    public void EachField_ShouldDrawOnAttributesOfItsOwnAccessLevel()
    {
        foreach (var field in EuFields.All.Where(field => field.View is not null && field.Name is not ("ratedCapacity" or "powerCapability" or "internalResistance" or "roundTripEnergyEfficiency" or "expectedLifetimeCyclesRest")))
        {
            Assert.All(field.Sources, number => Assert.True(
                AttributeCatalog.ByNumber(number).Audience == Levels[field.View!.Value],
                $"{field.Name} ({field.View}) draws on #{number}, which is {AttributeCatalog.ByNumber(number).Audience}"));
        }

        Assert.Equal(Audience.Public, AttributeCatalog.ByNumber(57).Audience);
    }

    [Fact]
    public void EachField_ShouldBeAFieldOfItsViewsSchema()
    {
        foreach (var field in EuFields.All)
        {
            var views = field.View is { } view ? [view] : Enum.GetValues<EuViewName>();
            Assert.All(views, view => Assert.True(
                Names(view, "properties").Contains(field.Name) || field.Name == EuFields.ContentSpecificationIds,
                $"{field.Name} isn't a field of the {view} schema"));
        }
    }

    [Theory]
    [InlineData(EuViewName.Pub)]
    [InlineData(EuViewName.Res1)]
    [InlineData(EuViewName.Res2)]
    [InlineData(EuViewName.Res3)]
    public void EveryRequiredField_ShouldBeInTheTable_MarkedRequired(EuViewName view)
    {
        foreach (var name in Names(view, "required"))
        {
            var field = EuFields.Named(name);
            Assert.True(field.Required, $"{name} is required by the {view} schema");
            Assert.True(field.View == view || field.View is null, $"{name} belongs to {view}");
        }

        Assert.All(EuFields.All.Where(field => field.Required && field.View == view), field => Assert.Contains(field.Name, Names(view, "required")));
    }

    [Fact]
    public void EachFieldsName_ShouldBeUnique_AndItsWordsPlain()
    {
        Assert.Equal(EuFields.All.Count, EuFields.All.Select(field => field.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.All(EuFields.All, field => Assert.Matches("^[A-Z][^.]*[^.]$", field.Words));
        Assert.All(EuFields.All.Where(field => field.Name != EuFields.ContentSpecificationIds), field => Assert.NotEmpty(field.Sources));
    }

    /// <summary>The entries of one of the copied code lists: the <c>skos:notation</c> of each concept.</summary>
    internal static HashSet<string> CodeList(string file) =>
        Notation().Matches(File.ReadAllText(DppTestFiles.RepoFile("web", "Dpp", "Schemas", "eu-batteries-1.0.0", "vocabs", file)))
            .Select(match => match.Groups[1].Value)
            .Where(code => code != Path.GetFileNameWithoutExtension(file))
            .ToHashSet(StringComparer.Ordinal);

    private static readonly Dictionary<string, string> ListOf = new(StringComparer.Ordinal)
    {
        [EuFormat.UnitBase] = "measurement-unit.ttl",
        [EuFormat.GranularityBase] = "granularity-level.ttl",
        [EuFormat.InstanceStatusBase] = "instance-status.ttl",
        [EuFormat.ObservedCharacteristicBase] = "observed-characteristic.ttl",
        [EuFormat.CategoryBase] = "battery-category.ttl",
        [EuFormat.ChemistryBase] = "battery-chemistry.ttl",
        [EuFormat.BatteryStatusBase] = "battery-status.ttl",
        [EuCodeLists.RawMaterialBase] = "critical-raw-material.ttl",
        [EuCodeLists.ChemicalSymbolBase] = "battery-chemical-symbol.ttl",
    };

    /// <summary>An address is an entry of the EU's list its prefix names.</summary>
    internal static void AssertOnTheEusList(string address)
    {
        var prefix = ListOf.Keys.SingleOrDefault(prefix => address.StartsWith(prefix, StringComparison.Ordinal));
        Assert.True(prefix is not null, $"{address} names no code list of the EU's");
        Assert.True(CodeList(ListOf[prefix!]).Contains(address[prefix!.Length..]), $"{address} isn't on the EU's list {ListOf[prefix]}");
    }

    [Fact]
    public void EveryCodeTheViewCanSend_ShouldBeOnTheEusLists()
    {
        var codes = EuFormat.DppStatuses.Values.Select(code => EuFormat.InstanceStatusBase + code)
            .Concat(EuFormat.Categories.Values.Select(code => EuFormat.CategoryBase + code))
            .Concat(EuFormat.Chemistries.Values.Select(code => EuFormat.ChemistryBase + code))
            .Concat(EuFormat.BatteryStatuses.Values.Select(code => EuFormat.BatteryStatusBase + code))
            .Concat(EuFormat.Units.Values.Select(EuFormat.Unit))
            .Concat(EuCodeLists.RawMaterials.Keys)
            .Concat(EuCodeLists.ChemicalSymbols.Keys)
            .Concat([EuFormat.NoneSymbol, EuFormat.Temperature, EuFormat.GranularityBase + "item"]);

        Assert.All(codes, AssertOnTheEusList);
        Assert.Equal(CodeList("battery-chemistry.ttl").Order(StringComparer.Ordinal), EuFormat.Chemistries.Values.Order(StringComparer.Ordinal));
        Assert.Equal(CodeList("battery-status.ttl").Order(StringComparer.Ordinal), EuFormat.BatteryStatuses.Values.Order(StringComparer.Ordinal));
        Assert.Equal(CodeList("critical-raw-material.ttl").Count, EuCodeLists.RawMaterials.Count);
    }

    /// <summary>Every address in a mapped passport (units included, which the mappings write themselves) is on the EU's lists.</summary>
    [Fact]
    public void EveryAddressInAMappedPassport_ShouldBeOnTheEusLists()
    {
        var combined = EuViewMapper.Map(EuViewMapperTests.SeedPassport(), DppTestSeed.Answers).Combined();
        var addresses = Strings(combined).Where(text => text.StartsWith(EuFormat.Repository, StringComparison.Ordinal) && text.Contains('#', StringComparison.Ordinal)).ToArray();

        Assert.Contains(EuFormat.Unit("reciprocalHour"), addresses);
        Assert.All(addresses, AssertOnTheEusList);
        Assert.All(combined["contentSpecificationIds"]!.AsArray(), id => Assert.Matches(@"^https://repository\.product-passport\.ec\.europa\.eu/(core|product/[a-z0-9-]+(/subgroup/[a-z0-9-]+)?)/1\.0\.0$", id!.GetValue<string>()));
    }

    internal static IEnumerable<string> Strings(JsonNode? node) => node switch
    {
        JsonObject parent => parent.SelectMany(pair => Strings(pair.Value)),
        JsonArray items => items.SelectMany(Strings),
        JsonValue value when value.TryGetValue<string>(out var text) => [text],
        _ => [],
    };

    [GeneratedRegex("skos:notation \"([A-Za-z0-9_-]+)\"")]
    private static partial Regex Notation();
}
