using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.EuView;
using BatteryPassWeb.Dpp.Values;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 140 (c), package EV: the EU's one spare-parts document (<c>sparePartReplacementDetails</c>) is #46 "Part numbers
/// for components" when the battery has one, and otherwise #47 "Information on sources of spare parts". The EU's format
/// takes one document with no extra field, so when the two differ the battery page says that only one was sent, and which.
/// </summary>
public sealed class EuSparePartsSourcesTests
{
    private const string PartNumbers = "https://passport.example.com/dpp/documents/doc-part-numbers";
    private const string Sources = "https://passport.example.com/dpp/documents/doc-spare-parts";
    private static readonly EuSchemas Schemas = EuSchemas.Load();

    private static AttributeValue Link(string url, string title) => new()
    {
        Value = new JsonObject { ["contentType"] = "application/pdf", ["url"] = url, ["language"] = "en-GB", ["resourceTitle"] = title },
        GeneratedAtUtc = DppTestSeed.GeneratedAtUtc,
        Source = "seed",
    };

    private static EuDocument Map(Action<BatteryPassWeb.Dpp.Assembly.PassportSources> change) =>
        EuViewMapper.Map(EuViewMapperTests.SeedPassport(change), DppTestSeed.Answers);

    [Fact]
    public void TheSeed_ShouldHoldTheSameDocumentAsBoth_SoThatAFullyFilledPassportHasNoGap()
    {
        var document = Map(_ => { });

        Assert.Equal(PartNumbers, document.Res1["sparePartReplacementDetails"]!["url"]!.GetValue<string>());
        Assert.DoesNotContain(document.Gaps, gap => gap.Field.Name == "sparePartReplacementDetails");
    }

    [Fact]
    public void ThePartNumbers_ShouldBeSent_WhenTheBatteryHasThem()
    {
        var document = Map(sources => sources.Model.Values["informationOnSourcesOfSpareParts"] = Link(Sources, "Sources of spare parts"));

        Assert.Equal(PartNumbers, document.Res1["sparePartReplacementDetails"]!["url"]!.GetValue<string>());
        Assert.Empty(Schemas.Check(EuViewName.Res1, document.Res1));
    }

    [Fact]
    public void TheSourcesOfSpareParts_ShouldBeSent_WhenThereAreNoPartNumbers()
    {
        var document = Map(sources =>
        {
            sources.Model.Values.Remove("partNumbersForComponents");
            sources.Model.Values["informationOnSourcesOfSpareParts"] = Link(Sources, "Sources of spare parts");
        });

        Assert.Equal(Sources, document.Res1["sparePartReplacementDetails"]!["url"]!.GetValue<string>());
        Assert.Equal("Sources of spare parts", document.Res1["sparePartReplacementDetails"]!["resourceTitle"]!.GetValue<string>());
        Assert.Empty(Schemas.Check(EuViewName.Res1, document.Res1));
        Assert.DoesNotContain(document.Gaps, gap => gap.Field.Name == "sparePartReplacementDetails");
    }

    [Fact]
    public void TheSourcesOfSpareParts_ShouldNotBeALackingLine_WhenTheyAreTheOnlyDocument()
    {
        var passport = EuViewMapperTests.SeedPassport(sources => sources.Model.Values.Remove("partNumbersForComponents"));

        var check = EuViewCheck.Of(EuViewMapper.Map(passport, DppTestSeed.Answers), version: 2);

        Assert.True(check.Passes);
        Assert.Empty(check.Lacking);
        Assert.Empty(check.SentInPart);
    }

    [Fact]
    public void TwoDifferentDocuments_ShouldSendThePartNumbers_AndSayThatOnlyOneCanBeSent()
    {
        var document = Map(sources => sources.Model.Values["informationOnSourcesOfSpareParts"] = Link(Sources, "Sources of spare parts"));

        var gap = Assert.Single(document.Gaps, gap => gap.Field.Name == "sparePartReplacementDetails");
        Assert.Equal(
            "only one document can be sent: #46 Part numbers for components was sent, #47 Information on sources of spare parts wasn't",
            gap.Why);
    }

    [Fact]
    public void TwoDifferentDocuments_ShouldBeListedAsSentInPart_AndTheViewStillPass()
    {
        var passport = EuViewMapperTests.SeedPassport(sources => sources.Model.Values["informationOnSourcesOfSpareParts"] = Link(Sources, "Sources of spare parts"));

        var check = EuViewCheck.Of(EuViewMapper.Map(passport, DppTestSeed.Answers), version: 2);

        Assert.True(check.Passes);
        Assert.Empty(check.Lacking);
        Assert.Equal(
            ["Spare parts document: only one document can be sent: #46 Part numbers for components was sent, #47 Information on sources of spare parts wasn't"],
            check.SentInPart);
    }

    [Fact]
    public void TwoDifferentDocuments_ShouldNotCountAsAMissingRequiredField()
    {
        var document = Map(sources => sources.Model.Values["informationOnSourcesOfSpareParts"] = Link(Sources, "Sources of spare parts"));

        Assert.Empty(document.Missing);
    }

    [Fact]
    public void NoSpareParts_ShouldCountAsAMissingRequiredField()
    {
        var document = Map(sources =>
        {
            sources.Model.Values.Remove("partNumbersForComponents");
            sources.Model.Values.Remove("informationOnSourcesOfSpareParts");
        });

        Assert.Equal(["sparePartReplacementDetails"], document.Missing.Select(gap => gap.Field.Name));
    }

    [Fact]
    public void TheSameDocumentInBoth_ShouldBeSentOnceWithoutANote()
    {
        var document = Map(sources => sources.Model.Values["informationOnSourcesOfSpareParts"] = Link(PartNumbers, "Part numbers for components"));

        Assert.Equal(PartNumbers, document.Res1["sparePartReplacementDetails"]!["url"]!.GetValue<string>());
        Assert.DoesNotContain(document.Gaps, gap => gap.Field.Name == "sparePartReplacementDetails");
    }

    [Fact]
    public void TwoUploadsOfTheSameFile_ShouldBeNoted_AsOneDocument_WhenTheCallerSaysTheirFilesMatch()
    {
        var passport = EuViewMapperTests.SeedPassport(sources => sources.Model.Values["informationOnSourcesOfSpareParts"] = Link(Sources, "Sources of spare parts"));

        var same = EuViewMapper.Map(passport, DppTestSeed.Answers with { SparePartsSameFile = true });
        var different = EuViewMapper.Map(passport, DppTestSeed.Answers with { SparePartsSameFile = false });

        Assert.DoesNotContain(same.Gaps, gap => gap.Field.Name == "sparePartReplacementDetails");
        Assert.Contains(different.Gaps, gap => gap.Field.Name == "sparePartReplacementDetails");
    }

    [Fact]
    public void ThePartNumbersAlone_ShouldBeSentWithoutANote()
    {
        var document = Map(sources => sources.Model.Values.Remove("informationOnSourcesOfSpareParts"));

        Assert.Equal(PartNumbers, document.Res1["sparePartReplacementDetails"]!["url"]!.GetValue<string>());
        Assert.DoesNotContain(document.Gaps, gap => gap.Field.Name == "sparePartReplacementDetails");
    }

    [Fact]
    public void NeitherDocument_ShouldBeALackingLine_NamingBoth()
    {
        var passport = EuViewMapperTests.SeedPassport(sources =>
        {
            sources.Model.Values.Remove("partNumbersForComponents");
            sources.Model.Values.Remove("informationOnSourcesOfSpareParts");
        });

        var check = EuViewCheck.Of(EuViewMapper.Map(passport, DppTestSeed.Answers), version: null);

        Assert.False(check.Passes);
        Assert.Contains(check.Lacking, line => line.StartsWith("Spare parts document:", StringComparison.Ordinal)
            && line.Contains("#46 Part numbers for components", StringComparison.Ordinal)
            && line.Contains("#47 Information on sources of spare parts", StringComparison.Ordinal));
    }

    [Fact]
    public void APartNumbersLinkTheViewCantUse_ShouldFallBackToTheSources_AndSayWhy()
    {
        var document = Map(sources =>
        {
            sources.Model.Values["partNumbersForComponents"] = Link("not a web address", "Part numbers");
            sources.Model.Values["informationOnSourcesOfSpareParts"] = Link(Sources, "Sources of spare parts");
        });

        Assert.Equal(Sources, document.Res1["sparePartReplacementDetails"]!["url"]!.GetValue<string>());
        var gap = Assert.Single(document.Gaps, gap => gap.Field.Name == "sparePartReplacementDetails");
        Assert.Contains("#46 Part numbers for components has no full web address", gap.Why, StringComparison.Ordinal);
        Assert.Empty(Schemas.Check(EuViewName.Res1, document.Res1));
    }
}
