using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// W2, P10 (the manager's walk-through of v3.22): in the site and operator editors the parts of the manufacturer's and the
/// operator's information stood two by two in 236 px boxes, so a name or a postal address was cut; and in a model's
/// Family section "A picture is set" was cut by 12 px beside its two buttons. A site's and an operator's parts now stand
/// one per line, each as wide as the column allows (up to 36rem); the picture's row gets the wider share of the Family
/// section, and its note never gets narrower than its words. The model, batch and battery editors are as they were.
/// </summary>
public sealed class EditorBoxWidthTests
{
    private static readonly string Css = ContrastRatio.Css("bp-product-data.css");

    private static string View(params string[] path) =>
        File.ReadAllText(DppTestFiles.RepoFile(["web", "Views", .. path])).Replace("\r\n", "\n", StringComparison.Ordinal);

    [Fact]
    public void ASitesAndAnOperatorsParts_ShouldStandOnePerLine_AsWideAsTheColumnAllows()
    {
        Assert.Contains("class=\"@(withMenu ? \"bp-edit-grid\" : \"d-grid\") bp-editor-body@(Model.Kind is TargetKind.Site or TargetKind.Operator ? \" bp-editor-parts-full\" : null)\"", View("ProductData", "_RecordEditor.cshtml"), StringComparison.Ordinal);

        var rule = ".bp-editor-parts-full .bp-attr-parts,\n.bp-editor-parts-full .bp-attr-parts:has(> label:nth-child(4):last-child) {\n  grid-template-columns: minmax(0, min(100%, 36rem));\n}";
        Assert.Contains(rule, Css, StringComparison.Ordinal);
        Assert.True(Css.IndexOf(rule, StringComparison.Ordinal) > Css.IndexOf(".bp-attr-parts:has(> label:nth-child(4):last-child) {", StringComparison.Ordinal)); // after the two-by-two rule

        // Everywhere else the parts keep their grid.
        Assert.Contains(".bp-attr-parts {\n  display: grid;\n  grid-template-columns: repeat(auto-fill, minmax(max(190px, (100% - 28px) / 3), 1fr));", Css, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFamilysPictureRow_ShouldGetTheWiderShare_AndItsNoteAllItsWords()
    {
        Assert.Contains(".bp-family-identity {\n  display: flex;\n  flex-wrap: wrap;\n  gap: 12px 20px;\n}", Css, StringComparison.Ordinal);
        Assert.Contains(".bp-family-identity-field {\n  display: grid;\n  flex: 1 1 260px;\n  min-width: 0;", Css, StringComparison.Ordinal);
        Assert.Contains(".bp-family-identity-field[data-upload-row] {\n  flex: 1.4 1 340px;\n}", Css, StringComparison.Ordinal);
        Assert.Contains(".bp-family-identity-field[data-upload-row] > .d-flex {\n  flex-wrap: wrap;\n}", Css, StringComparison.Ordinal);
        Assert.Contains(".bp-family-identity input[data-upload-name][readonly] {\n  flex: 1 1 8.5rem;\n  min-width: 8.5rem;", Css, StringComparison.Ordinal);
        Assert.DoesNotContain(".bp-family-identity {\n  display: grid;", Css, StringComparison.Ordinal);
    }
}
