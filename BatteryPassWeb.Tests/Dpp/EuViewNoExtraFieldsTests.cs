using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.EuView;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Item 2 of package R2: the EU view carries only what the EU's schema for the view names. The EU's shapes flag any field
/// they don't know (SEM-COM-MSG-013, question E15), and the JSON Schemas don't forbid extra keys at the top, so
/// <see cref="EuSchemas.Undeclared"/> looks for them; the app's values beyond the EU's list stay out of the EU view.
/// </summary>
public sealed class EuViewNoExtraFieldsTests
{
    private static readonly EuSchemas Schemas = EuSchemas.Load();

    [Theory]
    [InlineData(EuViewName.Pub, "pub-batteries-ind.json")]
    [InlineData(EuViewName.Res1, "res1-batteries-ind.json")]
    [InlineData(EuViewName.Res2, "res2-batteries-ind.json")]
    [InlineData(EuViewName.Res3, "res3-batteries-ind.json")]
    public void TheEusOwnExamples_ShouldHaveNoUndeclaredField(EuViewName view, string example)
    {
        Assert.Empty(Schemas.Undeclared(view, EuSchemasTests.Example(example)));
        Assert.Empty(Schemas.UndeclaredInAny(EuSchemasTests.Example("batteries-ind.json")));
    }

    [Fact]
    public void AFieldTheSchemaDoesntName_ShouldBeFound_AtAnyDepth()
    {
        var passport = EuSchemasTests.Example("pub-batteries-ind.json");
        passport["proof"] = new JsonObject { ["type"] = "DataIntegrityProof" };
        passport["batteryCarbonFootprintPerFunctionalUnit"] = 64;
        passport["manufacturingPlace"]!["street"] = "Calle 1";
        passport["powerLimit"]![0]!["note"] = "x";
        passport["minimalVoltage"]!["valueRange"]!["comment"] = "x";

        Assert.Equal(
            ["/proof", "/batteryCarbonFootprintPerFunctionalUnit", "/manufacturingPlace/street", "/powerLimit/0/note", "/minimalVoltage/valueRange/comment"],
            Schemas.Undeclared(EuViewName.Pub, passport).Order(Comparer<string>.Create((a, b) => Order(a) - Order(b))));

        static int Order(string pointer) => pointer switch
        {
            "/proof" => 0,
            "/batteryCarbonFootprintPerFunctionalUnit" => 1,
            "/manufacturingPlace/street" => 2,
            "/powerLimit/0/note" => 3,
            _ => 4,
        };
    }

    /// <summary>A language map's keys are languages, not fields: any tag is declared (its form is the schema's to check).</summary>
    [Fact]
    public void ALanguageMap_ShouldTakeAnyLanguage()
    {
        var passport = EuSchemasTests.Example("pub-batteries-ind.json");
        passport["extinguishingAgent"]!["sv-SE"] = "Vatten";

        Assert.Empty(Schemas.Undeclared(EuViewName.Pub, passport));
    }

    [Fact]
    public void ARestrictedField_ShouldBeUndeclaredInThePublicView()
    {
        var passport = EuSchemasTests.Example("pub-batteries-ind.json");
        passport["batteryStatus"] = EuFormat.BatteryStatusBase + "original";

        Assert.Equal(["/batteryStatus"], Schemas.Undeclared(EuViewName.Pub, passport));
        Assert.Empty(Schemas.UndeclaredInAny(passport));
    }

    [Theory]
    [InlineData(EuViewName.Pub)]
    [InlineData(EuViewName.Res1)]
    [InlineData(EuViewName.Res2)]
    [InlineData(EuViewName.Res3)]
    public void TheMappedViews_ShouldHaveNoUndeclaredField(EuViewName view)
    {
        var document = EuViewMapper.Map(EuViewMapperTests.SeedPassport(), DppTestSeed.Answers);

        Assert.Empty(Schemas.Undeclared(view, document.View(view)));
        Assert.Empty(Schemas.UndeclaredInAny(document.Combined()));
    }

    /// <summary>
    /// G34: carbon footprint, recycled content, due diligence, the identifiers the EU doesn't list (#1, #7, #12, #13), the
    /// extreme-temperature times (E1–E4, no longer kept since decision 120), the old document links the EU's texts replace (#54–#56), the symbol pictures
    /// (#23, #24) and the live readings the EU wants as histograms (#63, #87) stay in the app's own format only.
    /// </summary>
    [Fact]
    public void TheAppsValuesBeyondTheEusList_ShouldStayOutOfTheEuView()
    {
        var passport = EuViewMapperTests.SeedPassport();
        passport["proof"] = new JsonObject { ["proofValue"] = "z-signature" };
        var combined = EuViewMapper.Map(passport, DppTestSeed.Answers).Combined();
        var strings = EuFieldsTests.Strings(combined).ToHashSet(StringComparer.Ordinal);

        // #47 is no longer here: decision 140 (c) sends it as the spare-parts document when there are no part numbers (EuSparePartsSourcesTests).
        int[] kept = [1, 7, 12, 13, 23, 24, 25, 27, 30, 31, 32, 33, 34, 35, 36, 38, 49, 50, 51, 52, 54, 55, 56, 63, 87];
        foreach (var number in kept)
        {
            var attribute = AttributeCatalog.ByNumber(number);
            // #23 shares its name with the EU's field, which is a plain "true" in place of the app's link to the picture.
            Assert.True(number == 23 ? combined[attribute.Property]!.GetValue<bool>() : combined[attribute.Property] is null, attribute.Label);
            Assert.True(Find(passport, attribute) is not null, $"the seed holds {attribute.Label}");
            if (Find(passport, attribute) is { } value)
            {
                foreach (var text in EuFieldsTests.Strings(value).Where(text => text.Length > 3 && !Shared(text)))
                {
                    Assert.DoesNotContain(text, strings);
                }
            }
        }

        Assert.Null(combined["proof"]);
        Assert.DoesNotContain("z-signature", strings);
        Assert.DoesNotContain(PassportAssembler.DppSchemaVersion, strings);

        // Texts the seed also holds under an EU field, or document fields every link has.
        static bool Shared(string text) => text is "en-GB" or "application/pdf" or "text/html" or "image/svg+xml" or "image/png"
            || text.StartsWith("The crossed-out wheeled bin", StringComparison.Ordinal)
            || text is "Example Battery Systems AB" or "Example Batteries";
    }

    /// <summary>The app's own format is unchanged: the passport the assembler makes still carries those values.</summary>
    [Fact]
    public void TheAppsOwnPassport_ShouldStillCarryThem()
    {
        var passport = EuViewMapperTests.SeedPassport();

        Assert.Equal(PassportAssembler.DppSchemaVersion, passport["dppHeader"]!["dppSchemaVersion"]!.GetValue<string>());
        Assert.NotNull(passport["batteryPassportData"]!["batteryCarbonFootprint"]!["batteryCarbonFootprintPerFunctionalUnit"]);
        Assert.NotNull(passport["batteryPassportData"]!["circularityAndResourceEfficiency"]!["nickelRecycledContentShare"]);
        Assert.Null(passport["contentSpecificationIds"]);
    }

    private static JsonNode? Find(JsonObject passport, AttributeDefinition attribute)
    {
        JsonNode? node = passport;
        foreach (var name in attribute.Path.Split('.'))
        {
            node = node?[name];
        }

        return node;
    }
}
