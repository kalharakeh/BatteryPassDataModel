using BatteryPassWeb.Dpp.Loading;
using BatteryPassWeb.Tests.Dpp;
using static BatteryPassWeb.Tests.Loading.LoadTesting;

namespace BatteryPassWeb.Tests.Loading;

/// <summary>
/// Package SV1: the Models sheet's Performance and durability values are the software versions' now, so a load doesn't
/// read them. It says so only when one of those cells is filled, for a model it creates as for one it changes.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class VersionRowsNoteTests(MongoFixture mongo)
{
    private const string Note = "The Performance and durability values in the Models sheet were not loaded; set them on the model's software version page.";

    [Fact]
    public async Task AFilledPerformanceCell_ShouldGiveTheNote_ForAModelTheLoadCreates()
    {
        var rig = await EmptyAsync(mongo);

        var check = await rig.CheckAsync(Core());

        Assert.Equal(ProductDataLoader.VersionRowsNote, Note);
        Assert.Contains(Note, check.Notes);
    }

    [Fact]
    public async Task NoFilledPerformanceCell_ShouldGiveNoNote()
    {
        var rig = Around(await PublicationTesting.PublishedRigAsync(mongo));
        var workbook = FilledWorkbook.Empty()
            .Set(FamilySheet, "family|Name", "Core", "Test battery family")
            .Set(ModelSheet, "model|Name", "Core800", "EXB-NMC-100")
            .Clear(ModelSheet, "model|Name", "Core800s")
            .Clear(ModelSheet, "model|Name", "Core700")
            .SetNumber(ModelSheet, "model|batteryMass|gramKilogramValue", "Core800", 480);

        var check = await rig.CheckAsync(workbook, []);

        Assert.DoesNotContain(check.Notes, note => note.Contains("Performance and durability", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OnePerformanceCellFilled_ShouldGiveTheNote_ForAModelTheLoadChanges()
    {
        var rig = Around(await PublicationTesting.PublishedRigAsync(mongo));
        var workbook = FilledWorkbook.Empty()
            .Set(FamilySheet, "family|Name", "Core", "Test battery family")
            .Set(ModelSheet, "model|Name", "Core800", "EXB-NMC-100")
            .Clear(ModelSheet, "model|Name", "Core800s")
            .Clear(ModelSheet, "model|Name", "Core700")
            .SetNumber(ModelSheet, "model|maximumVoltage|voltValue", "Core800", 740);

        var check = await rig.CheckAsync(workbook, []);

        Assert.Contains(Note, check.Notes);
    }
}
