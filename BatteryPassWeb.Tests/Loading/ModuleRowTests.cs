using BatteryPassWeb.Dpp.Loading;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Loading;

/// <summary>
/// Decision 146: the template has no row "Modules: short description" since v3.28. A workbook handed out earlier still
/// has it: that workbook still loads, and a filled module cell is noted, never saved.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class ModuleRowTests(MongoFixture mongo)
{
    [Fact]
    public void TheTemplate_ShouldHaveNoModuleRow_AndTheV327TemplateHadOne()
    {
        static bool HasModuleRow(FilledWorkbook workbook)
        {
            var (book, problem) = XlsxReader.Read(workbook.Bytes());
            Assert.Null(problem);
            var read = LoadWorkbook.Read(book!, new LoadFields(AttributeFormsTests.Forms));
            Assert.Empty(read.Problems.Select(item => item.Text));
            return read.Models.RowNames.ContainsKey("model|ModuleDescription");
        }

        Assert.False(HasModuleRow(FilledWorkbook.Empty()));
        Assert.True(HasModuleRow(FilledWorkbook.BeforeV328()));
    }

    [Fact]
    public async Task AFilledModuleCellOfAnOlderWorkbook_ShouldBeNoted_AndNeverSaved()
    {
        var rig = await LoadTesting.EmptyAsync(mongo);
        var workbook = LoadTesting.Core(FilledWorkbook.BeforeV328())
            .Set(LoadTesting.ModelSheet, "model|ModuleDescription", "Core800", "Ten liquid-cooled modules");

        var check = await rig.CheckAsync(workbook);
        var result = await rig.LoadAsync(workbook);

        Assert.True(result.Loaded, string.Join(" | ", result.Check.Problems.Select(item => item.Text)));
        Assert.Contains(LoadFields.ModuleDescriptionIgnored, check.Records.Single(record => record.Name == "Core800").Notes);
        Assert.All(await rig.Store.ListAsync<BatteryModel>(), model => Assert.Null(model.ModuleDescription));
        Assert.Empty(await rig.AuditAsync(ProductDataPages.ModuleDescriptionEvent));
    }
}
