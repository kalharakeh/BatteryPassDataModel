using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Publication;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package E2, decision 140 (b): the dates the Commission's guidance V4 gives. The recycled content shares (#49 to #52)
/// aren't needed from February 2027 and come later, as Article 8 sets out; the due diligence report (#38) is required
/// from 18 August 2028; the carbon footprint's format is still to come in an implementing act. Only the words change:
/// none of these values blocks publishing, as before.
/// </summary>
public sealed class DateNotesTests
{
    private const string Later = "Not needed from February 2027; required later, as Article 8 sets out.";

    [Theory]
    [InlineData(49, "nickel")]
    [InlineData(50, "cobalt")]
    [InlineData(51, "lithium")]
    [InlineData(52, "lead")]
    public void RecycledContent_ShouldSayItIsNeededLater_InItsMarkerAndItsLine_BesideItsCondition(int number, string metal)
    {
        // The file's condition stays beside the date note (E2 review, 8).
        var line = $"Not needed when the battery contains no {metal}. {Later}";
        var attribute = AttributeCatalog.ByNumber(number);
        var field = new EditorField(AttributeFormsTests.Forms.For(attribute), new Dictionary<string, string>(), 0, null, null, false) { Answers = DppTestSeed.Answers };

        Assert.Equal("Not needed from Feb 2027", field.Marker);
        Assert.Equal(line, field.NeedLine);
        Assert.Equal(line, AttributeCatalog.ConditionOf(attribute));
        Assert.Equal(Need.Optional, PassportNeeds.NeedOf(attribute, DppTestSeed.Answers));
        Assert.False(field.IsMissing);
    }

    [Fact]
    public void APassportWithoutRecycledContentDueDiligenceOrCarbon_ShouldStillPublish()
    {
        var seed = DppTestSeed.Load();
        var passport = PassportAssembler.Assemble(seed.Sources, seed.Header);
        int[] numbers = [25, 30, 31, 32, 33, 34, 35, 36, 38, 49, 50, 51, 52];
        foreach (var attribute in numbers.Select(AttributeCatalog.ByNumber))
        {
            passport[AttributeDefinition.DataRoot]?[attribute.Section]?.AsObject().Remove(attribute.Property);
        }

        var report = new PublicationChecks(DppStoreTesting.Schemas).Check(passport, DppTestSeed.Answers);

        Assert.DoesNotContain(report.Blocking, line => numbers.Any(number => line.StartsWith($"#{number} ", StringComparison.Ordinal)));
        Assert.All(numbers.Where(number => number < 49), number => Assert.Equal(Need.Later, PassportNeeds.NeedOf(AttributeCatalog.ByNumber(number), DppTestSeed.Answers)));
    }

    [Fact]
    public void DueDiligence_ShouldBeRequiredFrom18August2028()
    {
        var note = RecordEditor.SectionNote(TargetKind.Model, "supplyChainDueDiligence");

        Assert.Contains("Required from 18 August 2028.", note, StringComparison.Ordinal);
        Assert.DoesNotContain("February 2027", note, StringComparison.Ordinal);
    }

    [Fact]
    public void CarbonFootprint_ShouldSayItsFormatIsStillToCome()
    {
        var note = RecordEditor.SectionNote(TargetKind.Model, "batteryCarbonFootprint");

        Assert.Contains("the EU's format for it is still to come in an implementing act", note, StringComparison.Ordinal);
    }
}
