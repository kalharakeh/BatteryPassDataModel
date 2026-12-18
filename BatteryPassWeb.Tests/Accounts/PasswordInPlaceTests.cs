using System.Reflection;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// Decision 145, item 4: a password made on a users page is shown in place. The page's script posts the same form with a
/// header; the action runs as before (same checks, same audit line) and the answer is JSON, never cached, with the password
/// taken out of TempData so the next page doesn't show it again. Without the header the page redirects as before.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class PasswordInPlaceTests(MongoFixture mongo)
{
    private const string NewPerson = "new.person@example.test";

    private static string Repo(params string[] parts) => File.ReadAllText(DppTestFiles.RepoFile(parts)).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>Runs the filter on an action's result as MVC does, as the script's request (or not).</summary>
    private static IActionResult InPlace(Controller page, IActionResult result, bool asked = true)
    {
        page.HttpContext.Request.Method = "POST";
        if (asked)
        {
            page.HttpContext.Request.Headers[PasswordInPlaceAttribute.Header] = "1";
        }

        var executed = new ActionExecutedContext(new ActionContext(page.HttpContext, new RouteData(), new ActionDescriptor()), [], page) { Result = result };
        new PasswordInPlaceAttribute().OnActionExecuted(executed);
        return executed.Result!;
    }

    private static PasswordInPlaceAnswer Answer(IActionResult result) =>
        Assert.IsType<PasswordInPlaceAnswer>(Assert.IsType<JsonResult>(result).Value);

    [Fact]
    public async Task ResetPassword_ShouldAnswerInPlace_WithThePasswordOnce_AndNeverCached()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var page = AccountRig.Form(rig.TeamMember(), ("change", "password"), ("email", AccountRig.NorthUser), ("make", "1"));

        var answer = Answer(InPlace(page, await page.SaveUser(CancellationToken.None)));

        Assert.True(answer.Ok);
        Assert.False(string.IsNullOrEmpty(answer.Password));
        Assert.StartsWith("Give this temporary password to North User.", answer.Line, StringComparison.Ordinal);
        Assert.True(await rig.AsksForANewPasswordAsync(AccountRig.NorthUser, answer.Password!));
        Assert.False(await rig.GetsInAsync(AccountRig.NorthUser, AccountRig.Password)); // their current password stops working
        Assert.Equal("no-store", page.Response.Headers.CacheControl.ToString());
        Assert.Null(AccountRig.Shown(page)); // taken out of TempData: the next page doesn't show it again
        Assert.DoesNotContain(answer.Password!, answer.Next, StringComparison.Ordinal);
        Assert.DoesNotContain(answer.Password!, answer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutTheScript_ShouldRedirectAndShowItOnTheNextPage_AsBefore()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var page = AccountRig.Form(rig.TeamMember(), ("change", "password"), ("email", AccountRig.NorthUser), ("make", "1"));

        var result = InPlace(page, await page.SaveUser(CancellationToken.None), asked: false);

        Assert.IsType<RedirectResult>(result);
        Assert.False(string.IsNullOrEmpty(AccountRig.Shown(page)));
    }

    [Fact]
    public async Task TheSameChecks_ShouldHold_AndARefusalCarriesNoPassword()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var south = AccountRig.Form(rig.ClusterAdmin(AccountRig.SouthAdmin), ("change", "password"), ("email", AccountRig.NorthUser), ("make", "1"));
        var own = AccountRig.Form(rig.TeamMember(), ("change", "password"), ("email", AccountRig.Team), ("make", "1"));

        var refused = Answer(InPlace(south, await south.SaveUser(CancellationToken.None)));
        var ownAccount = Answer(InPlace(own, await own.SaveUser(CancellationToken.None)));

        foreach (var answer in new[] { refused, ownAccount })
        {
            Assert.False(answer.Ok);
            Assert.False(string.IsNullOrEmpty(answer.Error));
            Assert.Null(answer.Password);
        }

        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, AccountRig.Password)); // nothing changed for them
    }

    [Fact]
    public async Task AddUserAndANewOneTimePassword_ShouldAnswerInPlace()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var add = AccountRig.Form(rig.TeamMember(), ("name", "New Person"), ("email", NewPerson), ("systemRole", AccessControlService.RoleNormalUser));

        var added = Answer(InPlace(add, await add.SaveUser(CancellationToken.None)));
        Assert.True(added.Ok);
        Assert.StartsWith("Give this one-time password to New Person.", added.Line, StringComparison.Ordinal);
        Assert.Contains("openUser=", added.Next, StringComparison.Ordinal); // the list opens on their row when the window closes

        var again = AccountRig.Form(rig.TeamMember(), ("email", NewPerson));
        var made = Answer(InPlace(again, await again.SendInvitation(CancellationToken.None)));
        Assert.True(made.Ok);
        Assert.NotEqual(added.Password, made.Password);
        Assert.False(await rig.GetsInAsync(NewPerson, added.Password!)); // only the newest works (W5)
        Assert.True(await rig.AsksForANewPasswordAsync(NewPerson, made.Password!));
    }

    [Fact]
    public async Task GiveGuestAccess_ShouldAnswerInPlace()
    {
        using var rig = await GuestRig.StartAsync(mongo);
        var page = GuestRig.Form(rig.As(AccountRig.NorthAdmin), ("name", "Guest Person"), ("email", GuestRig.Guest), ("clusterId", "north"), ("packId", rig.Named), ("endDate", "2026-12-20"));

        var answer = Answer(InPlace(page, await page.Grant(CancellationToken.None)));

        Assert.True(answer.Ok);
        Assert.Equal(GuestAccessController.GrantedNew, answer.Message);
        Assert.False(string.IsNullOrEmpty(answer.Password));
        Assert.Null(AccountRig.Shown(page));
    }

    [Fact]
    public void ThePasswordActions_ShouldAnswerInPlace_AndNoOthers()
    {
        var marked = new[] { typeof(AdminController), typeof(ClusterAdminController), typeof(GuestAccessController) }
            .SelectMany(type => type.GetMethods())
            .Where(method => method.GetCustomAttribute<PasswordInPlaceAttribute>() is not null)
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}")
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            ["AdminController.SaveUser", "AdminController.SendInvitation", "ClusterAdminController.SaveUser", "ClusterAdminController.SendInvitation", "GuestAccessController.Grant", "GuestAccessController.SendInvitation"],
            marked);
    }

    [Theory]
    [InlineData("Admin", "Clusters.cshtml", "/admin/clusters/save-user", "/admin/clusters/send-invitation")]
    [InlineData("ClusterAdmin", "Users.cshtml", "/cluster-admin/users/save", "/cluster-admin/users/send-invitation")]
    public void BothUsersPages_ShouldResetInPlace_WithOneButtonAndNoTyping(string folder, string file, string save, string invite)
    {
        var page = Repo("web", "Views", folder, file);
        var card = page[page.IndexOf("<h3>Reset password</h3>", StringComparison.Ordinal)..];
        card = card[..card.IndexOf("</section>", StringComparison.Ordinal)];

        Assert.Contains($"<form method=\"post\" action=\"{save}\" data-password-in-place>", card, StringComparison.Ordinal);
        Assert.Contains("<input type=\"hidden\" name=\"make\" value=\"1\" />", card, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"password\"", card, StringComparison.Ordinal); // no typing option
        Assert.Contains("data-confirm-message=\"Reset @(displayName)'s password? Their current password stops working.\"", card, StringComparison.Ordinal);
        Assert.Contains(">Reset password</button>", card, StringComparison.Ordinal);
        Assert.Contains("data-password-answer", card, StringComparison.Ordinal);
        Assert.DoesNotContain("Set a temporary password", page, StringComparison.Ordinal);

        Assert.Contains($"<form method=\"post\" action=\"{invite}\" data-password-in-place>", page, StringComparison.Ordinal);
        Assert.Contains("data-password-in-place data-password-then-list>", page, StringComparison.Ordinal); // Add user
        Assert.Contains("<button type=\"button\" class=\"bp-primary-button\" data-password-done hidden>Done</button>", page, StringComparison.Ordinal);
        Assert.Contains("<script src=\"~/js/bp-password-in-place.js\" asp-append-version=\"true\"></script>", page, StringComparison.Ordinal);
    }

    [Fact]
    public void TheGuestsPart_ShouldGiveAccessAndANewPasswordInPlace()
    {
        var guests = Repo("web", "Views", "ClusterAdmin", "_Guests.cshtml");

        Assert.Contains("<form method=\"post\" action=\"/cluster-admin/guests/grant\" class=\"bp-dialog-form\" data-password-in-place data-password-then-list>", guests, StringComparison.Ordinal);
        Assert.Contains("<form method=\"post\" action=\"/cluster-admin/guests/send-invitation\" data-password-in-place>", guests, StringComparison.Ordinal);
        Assert.Equal(2, guests.Split("data-password-place>").Length - 1); // the window and the row
        Assert.Equal(2, guests.Split("data-password-answer").Length - 1);
    }

    [Fact]
    public void TheScript_ShouldPostWithItsHeader_AndKeepThePasswordOutOfEverythingButTheBox()
    {
        var script = Repo("web", "wwwroot", "js", "bp-password-in-place.js");

        Assert.Contains("const header = 'X-Bp-Password-In-Place';", script, StringComparison.Ordinal);
        Assert.Equal(PasswordInPlaceAttribute.Header, "X-Bp-Password-In-Place");
        Assert.Contains("body: new FormData(form, submitter ?? undefined)", script, StringComparison.Ordinal); // with the anti-forgery field
        Assert.Contains("form.submit(); // the ordinary way", script, StringComparison.Ordinal);
        Assert.Contains("field.value = answer.password;", script, StringComparison.Ordinal);
        // Done brings the list back fresh, also when the next address only adds #guests to this one (found in the local check).
        Assert.Contains("target.search === window.location.search) window.location.reload();", script, StringComparison.Ordinal);
        Assert.Contains("if (sending.has(form)) return;", script, StringComparison.Ordinal); // a double press makes one password
        foreach (var leak in new[] { "console.", "localStorage", "sessionStorage", "history.", "location.hash", "innerHTML = answer", "?password" })
        {
            Assert.DoesNotContain(leak, script, StringComparison.Ordinal);
        }

        var confirm = Repo("web", "wwwroot", "js", "bp-confirm.js");
        Assert.Contains("window.bpPasswordInPlace(pendingForm, pendingButton);", confirm, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFilter_ShouldKeepThePasswordOutOfTheLog()
    {
        var filter = Repo("web", "Services", "PasswordInPlace.cs");

        Assert.DoesNotContain("ILogger", filter, StringComparison.Ordinal);
        Assert.Contains("Response.Headers.CacheControl = \"no-store\";", filter, StringComparison.Ordinal);
    }
}
