using System.Text;
using System.Text.RegularExpressions;

namespace BatteryPassWeb.Tests.Ownership;

/// <summary>
/// The authorship comments inside the owner's files (decision 142b), besides the file headers: 525 were written, in several
/// wordings; the test fails when fewer than 80 % of them remain.
/// </summary>
public sealed class AuthorshipCommentTests
{
    public const int Written = 525;

    public const int AtLeast = Written * 80 / 100;

    private static readonly Regex Name = new(@"Al[- ]Harakeh", RegexOptions.Compiled);

    internal static int Count() => SourceHeaderTests.ProductFiles()
        .Sum(path => File.ReadLines(path, Encoding.UTF8).Skip(2)
            .Count(IsAuthorshipComment));

    private static bool IsAuthorshipComment(string line)
    {
        var text = line.TrimStart();
        return Name.IsMatch(text) && (text.StartsWith("//", StringComparison.Ordinal) || text.StartsWith("/*", StringComparison.Ordinal) || text.StartsWith("@*", StringComparison.Ordinal) || text.StartsWith('#'));
    }

    [Fact]
    public void AuthorshipComments_ShouldMostlyRemain()
    {
        var count = Count();

        Assert.True(count >= AtLeast, $"only {count} of the {Written} authorship comments remain (at least {AtLeast} must)");
    }

    [Fact]
    public void AuthorshipComments_ShouldUseSeveralWordings()
    {
        var wordings = SourceHeaderTests.ProductFiles()
            .SelectMany(path => File.ReadLines(path, Encoding.UTF8).Skip(2))
            .Where(IsAuthorshipComment)
            .Select(line => line.Trim())
            .Distinct(StringComparer.Ordinal)
            .Count();

        Assert.True(wordings >= 20, $"only {wordings} wordings");
    }
}
