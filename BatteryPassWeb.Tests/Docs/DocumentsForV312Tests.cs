using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Docs;

/// <summary>
/// Package DD: the documents say what new-app-v3.12 does (the same file named on several rows is stored once; one new
/// index, no new setting) and the runbook deploys it. Text only: the words are read from the files, not from the code.
/// </summary>
public sealed class DocumentsForV312Tests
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

    // The version to deploy moved on to new-app-v3.13 (package ME): DocumentsForV313Tests pins it.

    [Fact]
    public void TheRunbook_ShouldSayAFileIsStoredOnce_AndThatAnEarlierVersionMustNotRunOnTheDatabaseAfterIt()
    {
        var bullet = Section(Read("docs", "aws-v3-cutover.md"), "- **Public documents kept in the app**", "\n\n");

        Assert.Contains("stored once", bullet, StringComparison.Ordinal);
        Assert.Contains("`sha256_length`", bullet, StringComparison.Ordinal);
        Assert.Contains("don't run an earlier version against it", bullet, StringComparison.Ordinal);
    }

    [Fact]
    public void TheReleaseNotes_ShouldHaveANewestSectionForV312_WithOneNewIndexAndNoNewSetting()
    {
        var notes = Read("RELEASE_NOTES.md");
        var v312 = notes.IndexOf("## new-app-v3.12", StringComparison.Ordinal);
        var v311 = notes.IndexOf("## new-app-v3.11", StringComparison.Ordinal);

        Assert.True(v312 >= 0 && v312 < v311, "newest first: v3.12, then v3.11");
        var section = notes[v312..v311];
        foreach (var heading in new[] { "### Before you update", "### For the team", "### For customers", "### For readers" })
        {
            Assert.Contains(heading, section, StringComparison.Ordinal);
        }

        var before = Section(section, "### Before you update", "### For the team");
        Assert.Contains("**One new index, no new setting.**", before, StringComparison.Ordinal);
        Assert.Contains("`sha256_length`", before, StringComparison.Ordinal);
        Assert.Contains("**Take the back-up first, as always**", before, StringComparison.Ordinal);
        Assert.Contains("stored once", section, StringComparison.Ordinal);
    }
}
