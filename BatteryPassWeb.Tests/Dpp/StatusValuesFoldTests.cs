namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package E2, U09: the status window asks what happened first (step 4b), and its second step no longer lays out every
/// value to re-state: they stay as they are, folded under "Change the values". The fold is open when a value is missing
/// or was refused, the script opens it for "Correct the values" and when the browser refuses a value on sending, so a
/// needed field is never hidden. No new field is asked for.
/// </summary>
public sealed class StatusValuesFoldTests
{
    private static string Read(params string[] parts) => File.ReadAllText(DppTestFiles.RepoFile(["web", .. parts]));

    [Fact]
    public void TheSecondStep_ShouldFoldTheValues_OpenWhenOneIsMissingOrRefused()
    {
        var dialog = Read("Views", "Batteries", "_StatusDialog.cshtml");

        // Sent open, so without the script nothing is hidden; a missing or refused value keeps it open (E2 review, 6).
        Assert.Contains("<details class=\"bp-status-values\" data-status-values open data-status-keep-open=\"@(Model.Restated.Sections.SelectMany(section => section.Fields).Any(field => field.IsMissing || field.Refusal is not null) ? \"true\" : \"false\")\">", dialog, StringComparison.Ordinal);
        Assert.Contains("<summary>Change the values</summary>", dialog, StringComparison.Ordinal);
        Assert.Contains("The battery's values stay as they are unless you change them.", dialog, StringComparison.Ordinal);
        Assert.True(dialog.IndexOf("data-status-values", StringComparison.Ordinal) < dialog.IndexOf("_EditorField.cshtml", StringComparison.Ordinal));
        Assert.True(dialog.IndexOf("</details>", StringComparison.Ordinal) < dialog.IndexOf("Save and publish a new version", StringComparison.Ordinal));
    }

    [Fact]
    public void TheScript_ShouldOpenTheFold_ForCorrectTheValuesAndARefusedValue()
    {
        var script = Read("wwwroot", "js", "bp-status-change.js");

        Assert.Contains("if (values && corrected && step === 2)", script, StringComparison.Ordinal);
        Assert.Contains("addEventListener('invalid'", script, StringComparison.Ordinal);
        Assert.Contains("if (fold && fold.dataset.statusKeepOpen !== 'true') {\n            fold.open = false;", script, StringComparison.Ordinal);
        Assert.Contains("closest('[data-status-values]')?.setAttribute('open', '')", script, StringComparison.Ordinal);
    }
}
