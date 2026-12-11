using BatteryPassWeb.Dpp.RegistryToken;
using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Docs;

/// <summary>
/// Package D6: the documents say what the app says after R1 and R3 (new-app-v3.9) and R2 and Q1 (new-app-v3.10): the
/// runbook's version, the registry's four settings and its first-day step, the Help's public-data parts and QR labels, the
/// test documents' new steps, the release notes' two sections and the decisions document's rows 93 to 102.
/// </summary>
public sealed class DocumentsForV39AndV310Tests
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

    [Theory]
    [InlineData("EU_REGISTRY_ISSUER")]
    [InlineData("EU_REGISTRY_JWKS_URL")]
    [InlineData("EU_REGISTRY_AUDIENCE")]
    [InlineData("EU_REGISTRY_ORG_ID")]
    public void TheRunbook_ShouldListEachRegistrySettingTheAppReads_InItsTableAndItsSettingsFile(string setting)
    {
        var runbook = Read("docs", "aws-v3-cutover.md");

        Assert.Contains(setting, RegistryTokenSettings.Names);
        Assert.Contains($"| `{setting}` |", runbook, StringComparison.Ordinal);
        Assert.Contains($"\"OptionName\": \"{setting}\"", runbook, StringComparison.Ordinal);
        Assert.Contains($"`{setting}`", Read("docs", "aws-elastic-beanstalk-deploy.md"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheRunbook_ShouldGiveTheAcceptanceAndProductionValues_AndSayAllFourOrNone()
    {
        var runbook = Read("docs", "aws-v3-cutover.md");

        foreach (var value in new[]
        {
            "https://auth.product-passport.ec.europa.eu",
            "https://auth.acc.product-passport.ec.europa.eu",
            "https://auth.product-passport.ec.europa.eu/oauth2/jwks",
            "https://auth.acc.product-passport.ec.europa.eu/oauth2/jwks",
            "`https://www.sib-scania-eubp.eu` (new;",
        })
        {
            Assert.Contains(value, runbook, StringComparison.Ordinal);
        }

        Assert.Contains("**All four `EU_REGISTRY_` settings, or none.**", runbook, StringComparison.Ordinal);
        Assert.Contains("**no closing slash**", runbook, StringComparison.Ordinal);
        Assert.Contains("Production doesn't start with only some of them", runbook, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRunbook_ShouldNameTheVersion_AndSayToLoadTheCoreWorkbookRightAfterUpdating()
    {
        var runbook = Read("docs", "aws-v3-cutover.md");

        Assert.DoesNotContain("new-app-v3.7", runbook, StringComparison.Ordinal);
        Assert.Contains("7. **Right after updating, before any status change or correction: load the filled Core workbook**", Section(runbook, "## 5. The day", "## 6. Checks after the switch"), StringComparison.Ordinal);
        Assert.Contains("So load the filled workbook right after updating", runbook, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRunbooksOverALimitCheck_ShouldSayAPassportAddressAskedForData()
    {
        var check = Section(Read("docs", "aws-v3-cutover.md"), "18. **Over a limit", "19. **What a passport's address answers");

        Assert.Contains("The API, the `.json` addresses and a passport address asked for data get `{\"error\": \"Too many requests.\"}` with status 429.", check, StringComparison.Ordinal);
        Assert.DoesNotContain("a request that asks for JSON", check, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRunbooksCheckNineteen_ShouldSayWhichAddressGivesWhichDocument_AndWhatAnUnknownTokenGets()
    {
        var check = Section(Read("docs", "aws-v3-cutover.md"), "19. **What a passport's address answers", "## 7. Restore points");

        Assert.Contains("\"digitalProductPassportId\"", check, StringComparison.Ordinal);
        Assert.Contains("contentSpecificationIds", check, StringComparison.Ordinal);
        Assert.Contains(".eu-proof.json", check, StringComparison.Ordinal);
        Assert.Contains("`dppHeader`", check, StringComparison.Ordinal);
        Assert.Contains("WWW-Authenticate: Bearer error=\"invalid_token\"", check, StringComparison.Ordinal);
        Assert.Contains("The EU registry's token check is on", check, StringComparison.Ordinal);
        Assert.Contains("Logging:LogLevel:Microsoft.AspNetCore", check, StringComparison.Ordinal);
    }

    [Fact]
    public void TheHelp_ShouldSayWhichAddressGivesWhichDocument()
    {
        var guide = Read("web", "Views", "Help", "Guide.cshtml");
        var api = Section(Read("web", "Views", "Help", "Index.cshtml"), "<article id=\"api-detail-public-data\"", "<article id=\"api-detail-clusters\"");

        Assert.Contains("<dt>The EU's DPP Registry</dt>", guide, StringComparison.Ordinal);
        Assert.Contains("the EU's battery format", Section(guide, "The public part as data.", "</p>"), StringComparison.Ordinal);
        Assert.Contains("only when the request names it (text/html or text/*)", api.Replace("<code>", string.Empty).Replace("</code>", string.Empty), StringComparison.Ordinal);
        Assert.Contains(".eu-proof.json", api, StringComparison.Ordinal);
        Assert.Contains("<strong>not</strong> JCS (RFC 8785)", api, StringComparison.Ordinal);
        Assert.Contains("An API token is not for these addresses.", api, StringComparison.Ordinal);
        Assert.DoesNotContain("which gets the page, so programs should use", api, StringComparison.Ordinal);
        Assert.DoesNotContain("the official format's names", api, StringComparison.Ordinal);
    }

    [Fact]
    public void TheHelp_ShouldSayWhatTheEuValuesNeed_AndHowTheQrLabelsPrint()
    {
        var guide = Read("web", "Views", "Help", "Guide.cshtml");
        var workflow = Section(guide, "id=\"workflow\"", "id=\"load-excel\"");
        var ids = Section(guide, "id=\"battery-ids\"", "id=\"lifecycle\"");

        Assert.Contains("VPC8C05-SWE-2026", workflow, StringComparison.Ordinal);
        Assert.Contains("the EU's list of 34", workflow, StringComparison.Ordinal);
        Assert.Contains("45 milliohm is 0.045", workflow, StringComparison.Ordinal);
        Assert.Contains("a voltage without its test temperatures", workflow, StringComparison.Ordinal);
        Assert.Contains("ten short end-of-life texts", workflow, StringComparison.Ordinal);
        Assert.Contains("tick which symbol the label shows", workflow, StringComparison.Ordinal);
        Assert.Contains("A workbook without them still loads", guide, StringComparison.Ordinal);
        Assert.Contains("<dt>EU format</dt>", guide, StringComparison.Ordinal);
        Assert.Contains("\"Export to Excel\" and \"Print labels\" at the top", ids, StringComparison.Ordinal);
        Assert.Contains("<dt>Print labels</dt>", ids, StringComparison.Ordinal);
        Assert.Contains("each QR code 45 mm square", ids, StringComparison.Ordinal);
        Assert.Contains("print at 100 % (actual size, not \"fit to page\")", ids, StringComparison.Ordinal);
        Assert.Contains("More than 600 labels come in parts.", ids, StringComparison.Ordinal);
    }

    [Fact]
    public void TheHelpsLabelWords_ShouldBeTheWordsOfThePages()
    {
        var labels = Read("web", "Views", "BatteryIds", "Labels.cshtml");

        Assert.Contains("Print or save as PDF", labels, StringComparison.Ordinal);
        Assert.Contains("Cut along the dashed lines.", labels, StringComparison.Ordinal);
        Assert.Contains("A4", labels, StringComparison.Ordinal);
        Assert.Contains("(actual size, not \"fit to page\")", labels, StringComparison.Ordinal);
        Assert.Contains("45 mm", labels, StringComparison.Ordinal);
    }

    [Fact]
    public void TheTestDocuments_ShouldScriptTheEuViewTheTokenAndTheLabels()
    {
        var pack = Read("docs", "qa-test-pack.md");
        var guide = Read("docs", "end-user-testing-guide.md");

        foreach (var row in new[] { "| G6f |", "| G6g |", "| G6h |", "| G6i |", "| G18 |", "| G19 |", "| G20 |", "| G21 |", "| G22 |" })
        {
            Assert.Contains(row, pack, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("get the page)", pack, StringComparison.Ordinal);
        Assert.Contains("`/dpp/{ID}` asked for data gives the EU's format", pack, StringComparison.Ordinal);
        Assert.Contains("The EU registry's token", pack, StringComparison.Ordinal);
        Assert.Contains("a passport address asked for data answer", pack, StringComparison.Ordinal);
        Assert.Contains("Then open the same address without `.json` in the browser", guide, StringComparison.Ordinal);
        Assert.Contains("**Right after updating: the Core workbook.**", guide, StringComparison.Ordinal);
        Assert.Contains("**The EU registry's token**", guide, StringComparison.Ordinal);
        Assert.Contains("then Print labels", guide, StringComparison.Ordinal);
    }

    [Fact]
    public void TheReleaseNotes_ShouldHaveASectionForEachOfTheTwoVersions_WithWhatToDoAfterUpdating()
    {
        var notes = Read("RELEASE_NOTES.md");
        var v310 = notes.IndexOf("## new-app-v3.10", StringComparison.Ordinal);
        var v39 = notes.IndexOf("## new-app-v3.9", StringComparison.Ordinal);
        var v37 = notes.IndexOf("## new-app-v3.7", StringComparison.Ordinal);

        Assert.True(v310 >= 0 && v310 < v39 && v39 < v37, "newest first: v3.10, v3.9, v3.7");
        foreach (var section in new[] { notes[v310..v39], notes[v39..v37] })
        {
            Assert.Contains("### Before you update", section, StringComparison.Ordinal);
            Assert.Contains("### For the team", section, StringComparison.Ordinal);
            Assert.Contains("### For customers", section, StringComparison.Ordinal);
            Assert.Contains("### For readers", section, StringComparison.Ordinal);
        }

        var before39 = Section(notes, "## new-app-v3.9", "### For the team");
        Assert.Contains("Load the filled Core workbook right after updating, before any status change.", before39, StringComparison.Ordinal);
        foreach (var setting in RegistryTokenSettings.Names)
        {
            Assert.Contains($"`{setting}`", before39, StringComparison.Ordinal);
        }

        Assert.Contains("`*/*` or no `Accept` header now gets data", before39, StringComparison.Ordinal);
        Assert.Contains("(`Authorization: Basic …`) now gets 401", before39, StringComparison.Ordinal);
        Assert.Contains("Print labels", notes[v310..v39], StringComparison.Ordinal);
    }

    [Fact]
    public void TheDecisionsDocument_ShouldHaveRowsNinetyThreeToOneHundredAndTwo_InOrder()
    {
        var decisions = Read("docs", "superpowers", "specs", "2026-10-28-dpp-v3-compliance-rebuild-decisions.md");
        var last = -1;
        for (var number = 92; number <= 102; number++)
        {
            var at = decisions.IndexOf($"\n| {number} | ", StringComparison.Ordinal);
            Assert.True(at > last, $"decision {number} follows decision {number - 1}");
            last = at;
        }

        Assert.Contains("`new-app-v3.10`", Section(decisions, "\n| 100 | ", "\n| 101 | "), StringComparison.Ordinal);
        Assert.Contains("uploaded to the app", Section(decisions, "\n| 101 | ", "\n| 102 | "), StringComparison.Ordinal);
        Assert.DoesNotContain("DUNS 778474481", Section(decisions, "\n| 102 | ", "\n\n"), StringComparison.Ordinal);
    }
}
