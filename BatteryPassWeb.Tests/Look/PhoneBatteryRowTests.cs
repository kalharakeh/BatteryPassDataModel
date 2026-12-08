using System.Net;
using System.Text.RegularExpressions;
using BatteryPassWeb.Dpp.Demo;
using BatteryPassWeb.Tests.Demo;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.Extensions.DependencyInjection;

namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// Finding P03: on a phone a battery is a short row (serial number, model, two badges, "Open"). "Create battery",
/// "Check all passports now" and the intro card stay off the phone. The computer page is as before.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class PhoneBatteryRowTests(MongoFixture mongo)
{
    private static string Css() => File.ReadAllText(DppTestFiles.RepoFile("web", "wwwroot", "css", "bp-lists.css")).Replace("\r\n", "\n", StringComparison.Ordinal);

    private async Task<string> PageAsync(string path, string email)
    {
        await using var site = await ShellSite.StartAsync(mongo.NewContext());
        await site.Services.GetRequiredService<DemoDataService>().ResetAsync(DemoRig.Who);
        await ToDoPageViewTests.AddTeamAsync(site);
        var (status, body, _) = await site.GetAsync(path, email);
        Assert.Equal(HttpStatusCode.OK, status);
        return WebUtility.HtmlDecode(body);
    }

    [Theory]
    [InlineData("/admin/batteries", ToDoPageViewTests.Team)]
    [InlineData("/registry", "demo.north.user@example.test")]
    [InlineData("/cluster-admin/batteries", "demo.north.admin@example.test")]
    public async Task EachRow_ShouldHaveAnOpenButton_LeadingWhereTheSerialNumberLeads(string path, string email)
    {
        var body = await PageAsync(path, email);

        Assert.Contains("bp-phone-rows", body, StringComparison.Ordinal);
        var serials = Regex.Matches(body, "<a href=\"([^\"]+)\" class=\"bp-battery-link[^\"]*\"[^>]*>([^<]+)</a>");
        var opens = Regex.Matches(body, "<td class=\"bp-phone-open\"><a href=\"([^\"]+)\"[^>]*>Open<span class=\"visually-hidden\"> ([^<]+)</span></a></td>");
        Assert.NotEmpty(serials);
        Assert.Equal(
            serials.Select(match => (match.Groups[1].Value, match.Groups[2].Value)),
            opens.Select(match => (match.Groups[1].Value, match.Groups[2].Value)));
    }

    [Fact]
    public async Task TheTeamsPage_ShouldKeepCreateCheckAllAndTheIntroCardOffThePhone()
    {
        var body = await PageAsync("/admin/batteries", ToDoPageViewTests.Team);

        Assert.Matches("<section class=\"[^\"]*bp-batteries-hero[^\"]*bp-desk-only[^\"]*\">", body);
        Assert.Matches("<form method=\"post\" action=\"/admin/batteries/check\" class=\"[^\"]*bp-desk-only[^\"]*\">", body);
        Assert.Matches("<a href=\"/admin/batteries/new\" class=\"[^\"]*bp-desk-only[^\"]*\">Create battery</a>", body);
    }

    [Fact]
    public void TheStyles_ShouldHideAndShowThePhonePartsByWidthOnly()
    {
        var css = Css();
        var phone = css[css.LastIndexOf("@media (max-width: 767px)", StringComparison.Ordinal)..];

        Assert.Contains(".bp-phone-rows .bp-phone-open { display: none; }", css, StringComparison.Ordinal); // the computer's row is as before
        Assert.Contains(".bp-desk-only { display: none !important; }", phone, StringComparison.Ordinal);
        Assert.DoesNotContain(".bp-desk-only", css[..css.LastIndexOf("@media (max-width: 767px)", StringComparison.Ordinal)], StringComparison.Ordinal);
        Assert.Contains("td.bp-phone-open", phone, StringComparison.Ordinal);
        Assert.Contains(".bp-badge-kind", phone, StringComparison.Ordinal); // the badges keep icon, shape and word; "Battery" and "Passport" stay for screen readers
    }
}
