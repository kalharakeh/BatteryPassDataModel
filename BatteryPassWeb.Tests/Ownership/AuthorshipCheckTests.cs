using System.Security.Claims;
using BatteryPassWeb.Configuration;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.AspNetCore.Http;

namespace BatteryPassWeb.Tests.Ownership;

/// <summary>
/// The start-up self-check and the authorship notice (decisions 142c point 8 and 142d): intact, nothing shows; with any
/// notice missing (simulated through the check's evidence), the log warns and the team and customer admins see one line on
/// their pages and on the About page, never a visitor, another role or the public passport pages. The app never stops.
/// </summary>
public sealed class AuthorshipCheckTests
{
    private static AuthorshipEvidence Real() =>
        AuthorshipEvidence.Read(typeof(AuthorshipCheck).Assembly, [SourceHeaderTests.RepoRoot()]);

    public static TheoryData<string, Func<AuthorshipEvidence, AuthorshipEvidence>> EachMissing() => new()
    {
        { "the ownership string", evidence => evidence with { OwnershipString = null } },
        { "the ownership string", evidence => evidence with { OwnershipString = "Battery Pass (c) 2026 Someone Else. Proprietary - all rights reserved." } },
        { "the watermark", evidence => evidence with { Watermark = "" } },
        { "the watermark", evidence => evidence with { Watermark = "BPASS-HANDOFF-2026-12-15-00000000-0000-0000-0000-000000000000" } },
        { "the embedded resource", evidence => evidence with { Resource = null } },
        { "the embedded resource", evidence => evidence with { Resource = "Battery Pass" } },
        { "the assembly metadata", evidence => evidence with { MetadataAuthorship = null } },
        { "the assembly metadata", evidence => evidence with { MetadataHandoff = "x" } },
        { "LICENSE", evidence => evidence with { License = null } },
        { "LICENSE", evidence => evidence with { License = "MIT License" } },
        { "NOTICE", evidence => evidence with { Notice = null } },
        { "NOTICE", evidence => evidence with { Notice = "Battery Pass NOTICE\nKassem Al-Harakeh\n" } },
    };

    private static ClaimsPrincipal Visitor => new(new ClaimsIdentity());

    [Fact]
    public void IntactCopy_ShouldFindNothingMissing_AndShowNoNotice()
    {
        var state = AuthorshipCheck.Judge(Real());

        Assert.False(state.Altered, string.Join(", ", state.Missing));
        Assert.Null(state.Warning);
        Assert.False(AuthorshipCheck.ShowNotice(state, OwnershipViews.SignedIn(AccessControlService.RoleAdmin), "/admin/batteries"));
    }

    [Fact]
    public void ProgramsOwnFolder_ShouldHoldLicenseAndNotice()
    {
        Assert.False(AuthorshipCheck.Judge(AuthorshipEvidence.Read(typeof(AuthorshipCheck).Assembly, [AppContext.BaseDirectory])).Altered);
    }

    [Theory]
    [MemberData(nameof(EachMissing))]
    public void AnyMissingNotice_ShouldBeFoundAndNamed_InTheStartupWarning(string named, Func<AuthorshipEvidence, AuthorshipEvidence> alter)
    {
        var state = AuthorshipCheck.Judge(alter(Real()));

        Assert.True(state.Altered);
        Assert.Equal([named], state.Missing);
        Assert.StartsWith("WARNING: The authorship notices in this copy of Battery Pass have been altered. See LICENSE. Missing or changed: ", state.Warning, StringComparison.Ordinal);
        Assert.Contains(named, state.Warning, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(EachMissing))]
    public void AnyMissingNotice_ShouldShowTheNotice_ToTheTeamAndCustomerAdminsOnly(string named, Func<AuthorshipEvidence, AuthorshipEvidence> alter)
    {
        var state = AuthorshipCheck.Judge(alter(Real()));
        Assert.Contains(named, state.Missing);

        Assert.True(AuthorshipCheck.ShowNotice(state, OwnershipViews.SignedIn(AccessControlService.RoleAdmin), "/admin/batteries"));
        Assert.True(AuthorshipCheck.ShowNotice(state, OwnershipViews.SignedIn(AccessControlService.RoleClusterAdmin), "/cluster-admin/batteries"));
        Assert.True(AuthorshipCheck.ShowNotice(state, OwnershipViews.SignedIn(AccessControlService.RoleAdmin), "/help"));
        foreach (var role in new[] { AccessControlService.RoleNormalUser, AccessControlService.RoleMarketSurveillanceAuthority, AccessControlService.RoleNotifiedBody, AccessControlService.RoleCommission, AccessControlService.RoleLiRepair, AccessControlService.RoleLiRecycling, AccessControlService.RoleLiTreatment })
        {
            Assert.False(AuthorshipCheck.ShowNotice(state, OwnershipViews.SignedIn(role), "/admin/batteries"));
        }

        Assert.False(AuthorshipCheck.ShowNotice(state, Visitor, "/login"));
        Assert.False(AuthorshipCheck.ShowNotice(state, Visitor, "/dpp/UN778474481-VBC-1"));
        Assert.False(AuthorshipCheck.ShowNotice(state, OwnershipViews.SignedIn(AccessControlService.RoleAdmin), "/dpp/UN778474481-VBC-1"));
        Assert.False(AuthorshipCheck.ShowNotice(state, OwnershipViews.SignedIn(AccessControlService.RoleAdmin), "/dpp/UN778474481-VBC-1/detail"));
        Assert.False(AuthorshipCheck.ShowNotice(state, OwnershipViews.SignedIn(AccessControlService.RoleClusterAdmin), new PathString("/dpp/UN778474481-VBC-1/v2")));
    }

    [Fact]
    public async Task AboutPage_ShouldShowTheNotice_WhenAltered_AndNotOtherwise()
    {
        var altered = await OwnershipViews.RenderAsync("/Views/About/Index.cshtml", new AboutPage("3.24.0", Altered: true), OwnershipViews.SignedIn(AccessControlService.RoleLiRepair), "/about");
        var intact = await OwnershipViews.RenderAsync("/Views/About/Index.cshtml", new AboutPage("3.24.0"), OwnershipViews.SignedIn(AccessControlService.RoleLiRepair), "/about");

        Assert.Contains("<p class=\"bp-warning bp-authorship-notice\" role=\"status\">The authorship notices in this copy of Battery Pass have been altered. See LICENSE.</p>", altered, StringComparison.Ordinal);
        Assert.DoesNotContain("bp-authorship-notice", intact, StringComparison.Ordinal);
    }

    [Fact]
    public void Layout_ShouldDrawTheNoticeAtTheTopOfMain_ThroughTheCheck()
    {
        var layout = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Shared", "_Layout.cshtml")).Replace("\r\n", "\n");

        Assert.Contains(
            "<main id=\"main-content\" tabindex=\"-1\" class=\"bp-main @mainClass\">\n            @if (BatteryPassWeb.Configuration.AuthorshipCheck.ShowNotice(authorship, User, requestPath))\n            {\n                <p class=\"bp-warning bp-authorship-notice\" role=\"status\">@BatteryPassWeb.Configuration.AuthorshipState.Notice</p>\n            }\n            @RenderBody()",
            layout,
            StringComparison.Ordinal);
        Assert.Contains("Context.RequestServices.GetService(typeof(BatteryPassWeb.Configuration.AuthorshipState)) as BatteryPassWeb.Configuration.AuthorshipState", layout, StringComparison.Ordinal);
    }

    [Fact]
    public void ProgramCs_ShouldRunTheCheckOnceAtStart_AndWarnAtEveryStart_WithoutStopping()
    {
        var program = File.ReadAllText(DppTestFiles.RepoFile("web", "Program.cs")).Replace("\r\n", "\n");

        Assert.Contains("var authorship = BatteryPassWeb.Configuration.AuthorshipCheck.AtStart(builder.Environment.ContentRootPath);\nbuilder.Services.AddSingleton(authorship);", program, StringComparison.Ordinal);
        Assert.Contains("if (authorship.Warning is { } authorshipWarning)\n{\n    app.Logger.LogWarning(\"{Authorship}\", authorshipWarning);\n}", program, StringComparison.Ordinal);
        Assert.DoesNotContain("authorship.Altered", program, StringComparison.Ordinal);
    }

    [Fact]
    public void TheState_ShouldBeReadOnlyByTheLayoutAndTheAboutPage_SoNoJsonOrSignedOutputCanChange()
    {
        var web = Path.Combine(SourceHeaderTests.RepoRoot(), "web");
        var readers = SourceHeaderTests.ProductFiles()
            .Where(path => path.StartsWith(web, StringComparison.OrdinalIgnoreCase))
            .Where(path => File.ReadAllText(path).Contains("AuthorshipState", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(web, path).Replace('\\', '/'))
            .Order(StringComparer.Ordinal);

        Assert.Equal(["Configuration/AuthorshipCheck.cs", "Controllers/AboutController.cs", "Views/About/Index.cshtml", "Views/Shared/_Layout.cshtml"], readers);
    }
}
