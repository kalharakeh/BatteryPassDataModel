using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Docs;

/// <summary>
/// Package ME: the documents say what new-app-v3.13 does (an export without a believable production date gives #17 its
/// own month; no new index, no new setting), the Help says it where it describes what an export fills, and the runbook
/// deploys it. Text only: the words are read from the files, not from the code.
/// </summary>
public sealed class DocumentsForV313Tests
{
    private static string Read(params string[] path) => File.ReadAllText(DppTestFiles.RepoFile(path)).Replace("\r\n", "\n");

    private static string Section(string text, string start, string end)
    {
        var from = text.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, start);
        var to = text.IndexOf(end, from + start.Length, StringComparison.Ordinal);
        Assert.True(to > from, end);
        return text[from..to];
    }

    [Fact]
    public void TheRunbook_ShouldNameNewAppV313_EverywhereItNamesTheVersionToDeploy()
    {
        var runbook = Read("docs", "aws-v3-cutover.md");

        Assert.Contains("brought up to `new-app-v3.13`", runbook, StringComparison.Ordinal);
        Assert.Contains("**New app:** the tag `new-app-v3.13`", runbook, StringComparison.Ordinal);
        Assert.Contains("then `new-app-v3.6` to `new-app-v3.13`", runbook, StringComparison.Ordinal);
        Assert.Contains("the tag `new-app-v3.13` on the go-live commit", runbook, StringComparison.Ordinal);
        Assert.Contains("check out `new-app-v3.13`", runbook, StringComparison.Ordinal);
        Assert.Contains("Upload, label `new-app-v3.13`", runbook, StringComparison.Ordinal);
        Assert.Contains("--version-label new-app-v3.13", runbook, StringComparison.Ordinal);
        Assert.Contains("running version is `new-app-v3.13`", runbook, StringComparison.Ordinal);
        Assert.Contains("update both to `new-app-v3.13`", runbook, StringComparison.Ordinal);
        Assert.Contains("the new app: the tag `new-app-v3.13` on `origin`", runbook, StringComparison.Ordinal);
        foreach (var old in new[] { "brought up to `new-app-v3.12`", "**New app:** the tag `new-app-v3.12`", "check out `new-app-v3.12`", "--version-label new-app-v3.12", "running version is `new-app-v3.12`", "update both to `new-app-v3.12`", "Upload, label `new-app-v3.12`", "the tag `new-app-v3.12` on the go-live commit" })
        {
            Assert.DoesNotContain(old, runbook, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheRunbooksRealBattery_ShouldSayTheExportsMonthBecomesTheManufacturingDate()
    {
        var check = Section(Read("docs", "aws-v3-cutover.md"), "9. **One real battery:**", "\n");

        Assert.Contains("the export's month", check, StringComparison.Ordinal);
        Assert.Contains("#17", check, StringComparison.Ordinal);
    }

    [Fact]
    public void TheReleaseNotes_ShouldHaveANewestSectionForV313_WithNoNewIndexAndNoNewSetting()
    {
        var notes = Read("RELEASE_NOTES.md");
        var v313 = notes.IndexOf("## new-app-v3.13", StringComparison.Ordinal);
        var v312 = notes.IndexOf("## new-app-v3.12", StringComparison.Ordinal);

        Assert.True(v313 >= 0 && v313 < v312, "newest first: v3.13, then v3.12");
        var section = notes[v313..v312];
        foreach (var heading in new[] { "### Before you update", "### For the team", "### For customers", "### For readers" })
        {
            Assert.Contains(heading, section, StringComparison.Ordinal);
        }

        var before = Section(section, "### Before you update", "### For the team");
        Assert.Contains("**Nothing to configure.**", before, StringComparison.Ordinal);
        Assert.Contains("**Take the back-up first, as always**", before, StringComparison.Ordinal);
        Assert.Contains("`exportedAt`", section, StringComparison.Ordinal);
        Assert.Contains("can be corrected", section, StringComparison.Ordinal);
    }

    [Fact]
    public void TheHelp_ShouldSayTheExportsMonthFillsTheManufacturingDate_WhereItSaysWhatAnExportFills()
    {
        var guide = Section(Read("web", "Views", "Help", "Guide.cshtml"), "Create the battery</a></strong>", "</li>");
        var api = Section(Read("web", "Views", "Help", "Index.cshtml"), "The body can also be the battery system's export as it is", "</p>");

        foreach (var text in new[] { guide, api })
        {
            Assert.Contains("the month of the export", text, StringComparison.Ordinal);
            Assert.Contains("before publishing", text, StringComparison.Ordinal);
        }

        Assert.Contains("A date typed here is kept", guide, StringComparison.Ordinal);
    }

    [Fact]
    public void TheTestDocuments_ShouldExpectTheExportsMonth_ForANewBatteryFromAnExport()
    {
        var step = Section(Read("docs", "end-user-testing-guide.md"), "22. New battery, with the battery system's export", "\n23. ");
        var item = Section(Read("docs", "qa-test-pack.md"), "- [ ] A new battery created with the battery system's export", "\n");

        Assert.Contains("the month of the export", step, StringComparison.Ordinal);
        Assert.Contains("A date typed on the form is kept", step, StringComparison.Ordinal);
        Assert.Contains("the month of the export", item, StringComparison.Ordinal);
        Assert.DoesNotContain("a production date of 2000-01 in the export isn't taken", item, StringComparison.Ordinal);
    }
}
