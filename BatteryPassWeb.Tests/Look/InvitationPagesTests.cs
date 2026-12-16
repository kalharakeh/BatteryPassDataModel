using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// G5a on the two users pages: "Add user" asks for no password, each row says whether the person is invited or their
/// invitation expired, and a row whose person hasn't chosen a password offers "Make a new one-time password" (decision 144).
/// </summary>
public sealed class InvitationPagesTests
{
    private static string Read(params string[] parts) => File.ReadAllText(DppTestFiles.RepoFile(parts)).Replace("\r\n", "\n");

    [Theory]
    [InlineData("Admin", "Clusters.cshtml", "/admin/clusters/send-invitation")]
    [InlineData("ClusterAdmin", "Users.cshtml", "/cluster-admin/users/send-invitation")]
    public void BothUsersPages_ShouldInviteAndOfferANewInvitation(string folder, string file, string action)
    {
        var page = Read("web", "Views", folder, file);
        var start = page.IndexOf("<dialog id=\"add-user-dialog\"", StringComparison.Ordinal);
        var window = page[start..page.IndexOf("</dialog>", start, StringComparison.Ordinal)];

        Assert.DoesNotContain("name=\"password\"", window, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"passwordConfirmation\"", window, StringComparison.Ordinal);
        Assert.Contains("one-time password", window, StringComparison.Ordinal);
        Assert.Contains("7 days", window, StringComparison.Ordinal);

        Assert.Contains("@if (user.Invitation is { } invitation)", page, StringComparison.Ordinal);
        Assert.Contains("user.InvitationOpen", page, StringComparison.Ordinal);
        Assert.Contains($"<form method=\"post\" action=\"{action}\" data-password-in-place>", page, StringComparison.Ordinal); // in place (decision 145)
        Assert.Contains(">Make a new one-time password</button>", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Send a new invitation", page, StringComparison.Ordinal);
        Assert.Contains("the app sends no e-mail", window, StringComparison.Ordinal);
    }

    [Fact]
    public void TheTemporaryPasswordPage_ShouldSayHowLongEachKindWorks()
    {
        var page = Read("web", "Views", "Login", "ChangeTemporaryPassword.cshtml");

        Assert.Contains("A temporary or one-time password works for 7 days", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Forgot password", page, StringComparison.Ordinal);
        Assert.DoesNotContain("60 minutes", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Temporary passwords expire after 60 minutes.", page, StringComparison.Ordinal);
    }
}
