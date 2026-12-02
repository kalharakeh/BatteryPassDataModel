using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Docs;

/// <summary>
/// Package D6, round two: the documents say what new-app-v3.11 does (public documents kept in the app, package D5,
/// decision 101; the nginx upload limit in the bundle, package PX; go-live by decision 103). Text only: the words are
/// read from the files, not from the code.
/// </summary>
public sealed class DocumentsForV311Tests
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
    public void TheRunbook_ShouldNameNewAppV311_EverywhereItNamesTheVersionToDeploy()
    {
        var runbook = Read("docs", "aws-v3-cutover.md");

        Assert.Contains("brought up to `new-app-v3.11`", runbook, StringComparison.Ordinal);
        Assert.Contains("**New app:** the tag `new-app-v3.11`", runbook, StringComparison.Ordinal);
        Assert.Contains("--version-label new-app-v3.11", runbook, StringComparison.Ordinal);
        Assert.Contains("running version is `new-app-v3.11`", runbook, StringComparison.Ordinal);
        Assert.Contains("update both to `new-app-v3.11`", runbook, StringComparison.Ordinal);
        Assert.Contains("the new app: the tag `new-app-v3.11` on `origin`", runbook, StringComparison.Ordinal);
        Assert.DoesNotContain("brought up to `new-app-v3.10`", runbook, StringComparison.Ordinal);
        Assert.DoesNotContain("running version is `new-app-v3.10`", runbook, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRunbook_ShouldKeepBothTheBundlesLimitAndTheRegistrysSettings_InSectionTwo()
    {
        var runbook = Read("docs", "aws-v3-cutover.md");

        Assert.DoesNotContain("<<<<<<<", runbook, StringComparison.Ordinal);
        Assert.DoesNotContain(">>>>>>>", runbook, StringComparison.Ordinal);
        var twelve = Section(runbook, "\n12. **The proxy's body limit", "\n13. ");
        Assert.Contains("nothing to configure", twelve, StringComparison.OrdinalIgnoreCase);
        var thirteen = Section(runbook, "\n13. **The EU registry's four settings**", "\n## 3.");
        Assert.Contains("All four, or none", thirteen, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRunbook_ShouldSayPublicFilesNeedNoSettingAndAreInTheBackedUpBucket_AndTheAddressCountsTowardsTheReadLimit()
    {
        var runbook = Read("docs", "aws-v3-cutover.md");
        var bullet = Section(runbook, "- **Public documents kept in the app**", "\n\n");

        Assert.Contains("`dpp_files`", bullet, StringComparison.Ordinal);
        Assert.Contains("the back-up already holds it", bullet, StringComparison.Ordinal);
        Assert.Contains("no new setting", bullet, StringComparison.Ordinal);
        Assert.Contains("`EXTERNAL_API_READ_RATE_LIMIT_PER_WINDOW`", bullet, StringComparison.Ordinal);
        Assert.Contains("a public document's download address (`/dpp/documents/…`)", runbook, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRunbook_ShouldHaveACheckForAPublicDocument_AndTellTheLoadStepAboutFilesAndToBeDone()
    {
        var runbook = Read("docs", "aws-v3-cutover.md");
        var check = Section(runbook, "\n20. **A public document kept in the app**", "\n## 7.");

        Assert.Contains("/dpp/documents/", check, StringComparison.Ordinal);
        Assert.Contains("asks for a sign-in", check, StringComparison.Ordinal);
        Assert.Contains("`dpp_files`", check, StringComparison.Ordinal);

        var step4 = Section(runbook, "\n4. **Load the product data from the Excel.**", "\n5. ");
        Assert.Contains("a PDF, PNG or JPEG of up to 10 MB each, at most 40 files in one load", step4, StringComparison.Ordinal);
        Assert.Contains("`TBD`", step4, StringComparison.Ordinal);
        Assert.Contains("is a problem that stops the load, naming the cell", step4, StringComparison.Ordinal);
        Assert.Contains("the name of a PDF, PNG or JPEG file (ending in .pdf, .png, .jpg or .jpeg)", step4, StringComparison.Ordinal);
        Assert.DoesNotContain("counts as the name of a file still to come", step4, StringComparison.Ordinal);
        Assert.Contains("Documents still to come", step4, StringComparison.Ordinal);
        Assert.Contains("`Cache-Control: public, max-age=3600`", check, StringComparison.Ordinal);
        Assert.Contains("`private, no-store`", check, StringComparison.Ordinal);
        Assert.Contains("A replaced passport", check, StringComparison.Ordinal);
    }

    [Fact]
    public void TheHelp_ShouldTellTheTeamAboutPublicFiles_OnThePagesAndInTheExcel()
    {
        var guide = Read("web", "Views", "Help", "Guide.cshtml");

        Assert.Contains("to your website or to a file kept in the app", guide, StringComparison.Ordinal);
        Assert.Contains("<dt>Public documents: a link or a file</dt>", guide, StringComparison.Ordinal);
        Assert.Contains("\"Upload a new file\" keeps the file in the app", guide, StringComparison.Ordinal);
        Assert.Contains("Anyone can open that address once a published passport uses it; until then it is the team's.", guide, StringComparison.Ordinal);
        Assert.Contains("<dt>Public documents as files</dt>", guide, StringComparison.Ordinal);
        Assert.Contains("a PDF, PNG or JPEG of up to 10 MB", guide, StringComparison.Ordinal);
        Assert.Contains("an SVG symbol stays a link or is converted to PNG", guide, StringComparison.Ordinal);
        Assert.Contains("<code>TBD</code>", guide, StringComparison.Ordinal);
        Assert.Contains("the name of a PDF, PNG or JPEG file (ending in .pdf, .png, .jpg or .jpeg)", guide, StringComparison.Ordinal);
        Assert.Contains("is a problem that stops the load and names the cell", guide, StringComparison.Ordinal);
        Assert.DoesNotContain("counts as a file still to come", guide, StringComparison.Ordinal);
        Assert.Contains("(a public document may be one of them, as a file)", guide, StringComparison.Ordinal);
    }

    [Fact]
    public void TheTestDocuments_ShouldHaveTheSteps_ForAPublicFile()
    {
        var pack = Read("docs", "qa-test-pack.md");
        foreach (var row in new[] { "| G8a |", "| G8b |", "| G8c |", "| G8d |" })
        {
            Assert.Contains(row, pack, StringComparison.Ordinal);
        }

        Assert.Contains("G8a to G8d", pack, StringComparison.Ordinal);
        Assert.Contains("`Cache-Control: public, max-age=3600` and an ETag", pack, StringComparison.Ordinal);
        Assert.Contains("still downloads its public file for a visitor", pack, StringComparison.Ordinal);
        Assert.Contains("`TBD` and `scania.com` are each a problem line naming the cell", pack, StringComparison.Ordinal);
        Assert.DoesNotContain("`TBD` is listed under", pack, StringComparison.Ordinal);
        Assert.Contains("still opens the first file", pack, StringComparison.Ordinal);

        var guide = Read("docs", "end-user-testing-guide.md");
        Assert.Contains("**A public document as a file.**", guide, StringComparison.Ordinal);
        Assert.Contains("**A public document uploaded on a page.**", guide, StringComparison.Ordinal);
        Assert.Contains("is a problem that stops the load, naming the cell", guide, StringComparison.Ordinal);
        Assert.DoesNotContain("`TBD` in a public row is listed", guide, StringComparison.Ordinal);
        Assert.Contains("- a public document kept in the app downloads for anyone once the battery is published; before that, only for the team.", guide, StringComparison.Ordinal);
    }

    [Fact]
    public void TheReleaseNotes_ShouldHaveANewestSectionForV311_WithNothingToConfigureAndABackUp()
    {
        var notes = Read("RELEASE_NOTES.md");
        var v311 = notes.IndexOf("## new-app-v3.11", StringComparison.Ordinal);
        var v310 = notes.IndexOf("## new-app-v3.10", StringComparison.Ordinal);

        Assert.True(v311 >= 0 && v311 < v310, "newest first: v3.11, then v3.10");
        var section = notes[v311..v310];
        foreach (var heading in new[] { "### Before you update", "### For the team", "### For customers", "### For readers" })
        {
            Assert.Contains(heading, section, StringComparison.Ordinal);
        }

        var before = Section(section, "### Before you update", "### For the team");
        Assert.Contains("**Nothing to configure.**", before, StringComparison.Ordinal);
        Assert.Contains("**Take the back-up first, as always**", before, StringComparison.Ordinal);
        Assert.Contains("`dpp_files`", before, StringComparison.Ordinal);
        Assert.Contains("`client_max_body_size 105M;`", before, StringComparison.Ordinal);
        Assert.Contains("`TBD`", before, StringComparison.Ordinal);
        Assert.Contains("the name of a PDF, PNG or JPEG file (ending in .pdf, .png, .jpg or .jpeg)", before, StringComparison.Ordinal);
        Assert.Contains("still a problem that stops the load, naming the cell", before, StringComparison.Ordinal);
        Assert.DoesNotContain("file still to come: the load goes ahead", before, StringComparison.Ordinal);
        Assert.Contains("`Cache-Control: public, max-age=3600`", section, StringComparison.Ordinal);
        Assert.Contains("`private, no-store`", section, StringComparison.Ordinal);
        Assert.Contains("public document may be a web link or a file", section, StringComparison.Ordinal);
        Assert.Contains("They download the documents from the passport.", section[section.IndexOf("### For readers", StringComparison.Ordinal)..], StringComparison.Ordinal);
    }

    [Fact]
    public void TheDecisionsDocument_ShouldHaveDecisionOneHundredAndThree_AfterOneHundredAndTwo()
    {
        var decisions = Read("docs", "superpowers", "specs", "2026-10-28-dpp-v3-compliance-rebuild-decisions.md");
        var at102 = decisions.IndexOf("\n| 102 | ", StringComparison.Ordinal);
        var at103 = decisions.IndexOf("\n| 103 | ", StringComparison.Ordinal);

        Assert.True(at102 >= 0 && at103 > at102);
        var row = Section(decisions, "\n| 103 | ", "\n\n");
        Assert.Contains("Monday 7 Dec", row, StringComparison.Ordinal);
        Assert.Contains("`new-app-v3.11`", row, StringComparison.Ordinal);
        Assert.Contains("decisions 101 to 103", decisions, StringComparison.Ordinal);
    }
}
