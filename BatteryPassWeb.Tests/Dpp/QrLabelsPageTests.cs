using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Look;
using Microsoft.Extensions.DependencyInjection;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 96: the "Print labels" page of the Battery IDs, modelled on the labels made by hand on 24 Nov 2026: A4, three
/// to a row, each QR code 45 mm square with the serial number and model under it and the address in small print, dashed
/// cut lines, and a table of the addresses at the end. The team's only. No QR decoder is among the test packages, so a
/// label's code is compared, rectangle for rectangle, with what the app's own <see cref="PassportQrCodeService"/> draws
/// for that label's address.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class QrLabelsPageTests(MongoFixture mongo)
{
    private const string Team = "team@example.test|Team|admin";
    private const string CustomerAdmin = "admin@customer.example.test|Customer admin|clusterAdmin";
    private const string Base = "https://www.sib-scania-eubp.eu";
    private static readonly PassportQrCodeService QrCodes = new();

    private sealed record Label(string Svg, string Serial, string? Model, string Address);

    /// <summary>A released ID as a release makes it, with the owner's ID settings.</summary>
    private static ReleasedBatteryId Id(string serial, string release = "rel-1", string? model = "model-c8s", string status = ReleasedIdStatuses.Available, string reference = "PO labels") => new()
    {
        Id = IdentifierForms.Clean(serial),
        SerialNumber = serial,
        Identifier = $"{Base}/25S/UN778474481-{serial}",
        ReleaseId = release,
        Reference = reference,
        ModelId = model,
        Status = status,
        ReleasedBy = "team@example.test",
        ReleasedAtUtc = new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc),
    };

    private async Task<ShellSite> SiteAsync(params ReleasedBatteryId[] ids)
    {
        var site = await ShellSite.StartAsync(mongo.NewContext());
        var store = site.Services.GetRequiredService<DppStore>();
        await store.InsertAsync(new BatteryModel { Id = "model-c8s", FamilyId = "family-core", Name = "Core800s" });
        await store.ReleasedIds.InsertManyAsync(ids);
        return site;
    }

    private static async Task<string> PageAsync(ShellSite site, string path)
    {
        var (status, body, _) = await site.GetAsync(path, claims: Team);
        Assert.Equal(HttpStatusCode.OK, status);
        return body.Replace("\r\n", "\n");
    }

    private static List<Label> Labels(string page) =>
        Regex.Matches(page, "<article class=\"bp-label\">(.*?)</article>", RegexOptions.Singleline)
            .Select(article => article.Groups[1].Value)
            .Select(inside => new Label(
                Regex.Match(inside, "<div class=\"bp-label-code\">\\s*(<svg.*</svg>)\\s*</div>", RegexOptions.Singleline).Groups[1].Value,
                Text(inside, "bp-label-serial")!,
                Text(inside, "bp-label-model"),
                Text(inside, "bp-label-address")!))
            .ToList();

    private static string? Text(string inside, string name) =>
        Regex.Match(inside, $"<div class=\"{name}\">(.*?)</div>", RegexOptions.Singleline) is { Success: true } match ? WebUtility.HtmlDecode(match.Groups[1].Value.Trim()) : null;

    /// <summary>What a code draws: everything inside its opening tag.</summary>
    private static string Drawing(string svg) => svg.Replace("\r\n", "\n")[(svg.IndexOf('>') + 1)..].Trim();

    private static void AssertTheAppsOwnCode(string address, string svg)
    {
        var own = QrCodes.GenerateSvg(address);
        Assert.Equal(Drawing(own), Drawing(svg));

        // It scales cleanly: a view box of the app's code, and no size of its own.
        var side = Regex.Match(own, "^<svg [^>]*? width=\"(\\d+)\"").Groups[1].Value;
        var opening = svg[..svg.IndexOf('>')];
        Assert.Contains($"viewBox=\"0 0 {side} {side}\"", opening, StringComparison.Ordinal);
        Assert.DoesNotContain($"width=\"{side}\"", opening, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EachLabel_ShouldHoldItsOwnRowsQrCode_WithItsSerialNumberModelAndAddress()
    {
        await using var site = await SiteAsync(Id("VPC8C05-02492"), Id("VPC7C05-01119"), Id("VPC8C05-04437"), Id("VPC8C05-09999", release: "rel-other"));

        var labels = Labels(await PageAsync(site, "/admin/battery-ids/labels?release=rel-1&voided=true"));

        Assert.Equal(["VPC7C05-01119", "VPC8C05-02492", "VPC8C05-04437"], labels.Select(label => label.Serial)); // this release's only, as its page lists them
        foreach (var label in labels)
        {
            Assert.Equal($"{Base}/25S/UN778474481-{label.Serial}", label.Address);
            Assert.Equal("Core800s", label.Model);
            AssertTheAppsOwnCode(label.Address, label.Svg);
        }

        Assert.Equal(3, labels.Select(label => label.Svg).Distinct().Count());
    }

    [Fact]
    public async Task ACore800sSerial_ShouldKeepItsSmallS_OnItsLabel()
    {
        await using var site = await SiteAsync(Id("VPC8C05s-00002"));

        var page = await PageAsync(site, "/admin/battery-ids/labels?release=rel-1");

        var label = Assert.Single(Labels(page));
        Assert.Equal("VPC8C05s-00002", label.Serial);
        Assert.Equal($"{Base}/25S/UN778474481-VPC8C05s-00002", label.Address);
        AssertTheAppsOwnCode($"{Base}/25S/UN778474481-VPC8C05s-00002", label.Svg);
        Assert.NotEqual(Drawing(QrCodes.GenerateSvg($"{Base}/25S/UN778474481-VPC8C05S-00002")), Drawing(label.Svg));
        Assert.DoesNotContain("VPC8C05S-00002", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePage_ShouldEndWithATableOfTheAddresses_AndSayToPrintAtActualSize()
    {
        await using var site = await SiteAsync(Id("VPC8C05s-00059"), Id("VPC8C05s-00060"));

        var page = await PageAsync(site, "/admin/battery-ids/labels?release=rel-1");

        Assert.Contains("Print at 100 % (actual size, not \"fit to page\")", WebUtility.HtmlDecode(page), StringComparison.Ordinal);
        Assert.Contains("codes are 45 mm square", page, StringComparison.Ordinal);
        Assert.Contains("dashed lines", page, StringComparison.Ordinal);
        Assert.Contains("<h1>QR labels: PO labels (2 labels)</h1>", page, StringComparison.Ordinal);
        Assert.Contains("data-print-page", page, StringComparison.Ordinal);
        Assert.Contains("/css/bp-qr-labels.css", page, StringComparison.Ordinal);
        Assert.DoesNotContain("bp-topbar", page, StringComparison.Ordinal); // a sheet to print, without the app's bar and footer
        Assert.DoesNotContain("bp-footer", page, StringComparison.Ordinal);
        var table = page[page.IndexOf("<table class=\"bp-label-table\">", StringComparison.Ordinal)..];
        Assert.True(page.LastIndexOf("</article>", StringComparison.Ordinal) < page.IndexOf("<table class=\"bp-label-table\">", StringComparison.Ordinal));
        Assert.Equal(
            ["VPC8C05s-00059|Core800s|" + Base + "/25S/UN778474481-VPC8C05s-00059", "VPC8C05s-00060|Core800s|" + Base + "/25S/UN778474481-VPC8C05s-00060"],
            Regex.Matches(table, "<tr><td>(.*?)</td><td>(.*?)</td><td>(.*?)</td></tr>").Select(row => $"{row.Groups[1].Value}|{row.Groups[2].Value}|{row.Groups[3].Value}"));
    }

    [Fact]
    public void TheSheet_ShouldBeA4_ThreeToARow_With45mmCodes_CutLines_AndTheTableOnItsOwnPage()
    {
        var css = File.ReadAllText(DppTestFiles.RepoFile("web", "wwwroot", "css", "bp-qr-labels.css")).Replace("\r\n", "\n");

        Assert.Contains("@page {\n  size: A4;", css, StringComparison.Ordinal);
        Assert.Contains("grid-template-columns: repeat(3, minmax(0, 1fr));", css, StringComparison.Ordinal);
        Assert.Contains(".bp-label-code > svg {\n  display: block;\n  width: 45mm;\n  height: 45mm;\n}", css, StringComparison.Ordinal); // the code only, not the mark inside it
        Assert.Matches("\\.bp-label \\{[^}]*dashed[^}]*break-inside: avoid;", css);
        Assert.Matches("\\.bp-label-table \\{[^}]*break-before: page;", css);
        // The address breaks after a slash or a dash where it can, not in the middle of a number.
        Assert.Matches("\\.bp-label-address \\{[^}]*overflow-wrap: anywhere;", css);
        Assert.DoesNotContain("break-all", css, StringComparison.Ordinal);
        Assert.Contains("@media print {\n  .bp-labels-screen {\n    display: none !important;\n  }", css, StringComparison.Ordinal);
        Assert.Contains("document.querySelector('[data-print-page]')?.addEventListener('click', () => window.print());", File.ReadAllText(DppTestFiles.RepoFile("web", "wwwroot", "js", "bp-battery-ids.js")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnIdForAnyModel_ShouldShowNoModelOnItsLabel()
    {
        await using var site = await SiteAsync(Id("VPC8C05-04438", model: null));

        var page = await PageAsync(site, "/admin/battery-ids/labels?release=rel-1");

        Assert.Null(Assert.Single(Labels(page)).Model);
        Assert.Contains("<tr><td>VPC8C05-04438</td><td>Any model</td>", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AVoidedId_ShouldGetNoLabel_AndThePageSaysSo()
    {
        await using var site = await SiteAsync(
            Id("LBL-0001"), Id("LBL-0002", status: ReleasedIdStatuses.Voided), Id("LBL-0003", status: ReleasedIdStatuses.Used), Id("LBL-0004", status: ReleasedIdStatuses.Published));

        var page = await PageAsync(site, "/admin/battery-ids/labels?release=rel-1&voided=true");

        Assert.Equal(["LBL-0001", "LBL-0003", "LBL-0004"], Labels(page).Select(label => label.Serial));
        Assert.Contains("1 voided ID gets no label.", page, StringComparison.Ordinal);
        Assert.DoesNotContain("LBL-0002", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AllIds_ShouldPrintLabelsForTheIdsItShows()
    {
        await using var site = await SiteAsync(Id("LBL-0001"), Id("LBL-0002", release: "rel-2", reference: "PO two"), Id("OTHER-0001", release: "rel-2", reference: "PO two"));

        var all = await PageAsync(site, "/admin/battery-ids?tab=ids&q=LBL");
        var labels = await PageAsync(site, "/admin/battery-ids/labels?q=LBL");

        Assert.Contains("href=\"/admin/battery-ids/labels?q=LBL\"", all, StringComparison.Ordinal);
        Assert.Equal(["LBL-0001", "LBL-0002"], Labels(labels).Select(label => label.Serial).Order());
        Assert.Contains("<h1>QR labels (2 labels)</h1>", labels, StringComparison.Ordinal);
        Assert.Contains("href=\"/admin/battery-ids?tab=ids&amp;q=LBL\"", labels, StringComparison.Ordinal); // back to the same list
    }

    [Fact]
    public async Task AReleasesPageAndItsRow_ShouldOfferItsLabels_UnlessAllItsIdsAreVoided()
    {
        await using var site = await SiteAsync(Id("LBL-0001"), Id("GONE-0001", release: "rel-gone", status: ReleasedIdStatuses.Voided, reference: "PO gone"));
        const string link = "href=\"/admin/battery-ids/labels?release=rel-1&amp;voided=true\"";

        var list = await PageAsync(site, "/admin/battery-ids?voided=true");
        var release = await PageAsync(site, "/admin/battery-ids/releases/rel-1");
        var gone = await PageAsync(site, "/admin/battery-ids/releases/rel-gone");

        Assert.Contains(link, list.Replace("&voided", "&amp;voided"), StringComparison.Ordinal);
        Assert.Contains(link, release, StringComparison.Ordinal);
        Assert.Contains("Print labels", release, StringComparison.Ordinal);
        Assert.DoesNotContain("labels?release=rel-gone", list, StringComparison.Ordinal);
        Assert.DoesNotContain("/admin/battery-ids/labels", gone, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePrintLabelsPage_ShouldBeTheTeamsOnly()
    {
        await using var site = await SiteAsync(Id("LBL-0001"));
        const string path = "/admin/battery-ids/labels?release=rel-1";

        var visitor = await site.GetAsync(path);
        var customerAdmin = await site.GetAsync(path, claims: CustomerAdmin);
        var team = await site.GetAsync(path, claims: Team);

        Assert.Equal(HttpStatusCode.Redirect, visitor.Status);
        Assert.StartsWith("/login?ReturnUrl=", visitor.Location, StringComparison.Ordinal);
        Assert.Equal((HttpStatusCode.Redirect, "/not-allowed"), (customerAdmin.Status, customerAdmin.Location));
        Assert.DoesNotContain("LBL-0001", visitor.Body + customerAdmin.Body, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, team.Status);
    }

    [Fact]
    public async Task AnUnknownRelease_ShouldBeNotFound_AndAListWithoutIdsShouldSayThereIsNothingToPrint()
    {
        await using var site = await SiteAsync(Id("LBL-0001"));

        var unknown = await site.GetAsync("/admin/battery-ids/labels?release=no-such-release", claims: Team);
        var none = await PageAsync(site, "/admin/battery-ids/labels?q=NOSUCH");

        Assert.Equal(HttpStatusCode.NotFound, unknown.Status);
        Assert.Empty(Labels(none));
        Assert.Contains("There is no ID here to print a label for.", none, StringComparison.Ordinal);
        Assert.DoesNotContain("<table", none, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AVeryLargeSet_ShouldComeInPartsOf600()
    {
        await using var site = await SiteAsync(Enumerable.Range(1, 601).Select(number => Id(string.Create(CultureInfo.InvariantCulture, $"BIG-{number:0000}"))).ToArray());

        var first = await PageAsync(site, "/admin/battery-ids/labels?release=rel-1");
        var second = await PageAsync(site, "/admin/battery-ids/labels?release=rel-1&part=2");
        var beyond = await PageAsync(site, "/admin/battery-ids/labels?release=rel-1&part=99");

        Assert.Equal(600, Labels(first).Count);
        Assert.Equal("BIG-0601", Assert.Single(Labels(second)).Serial);
        Assert.Equal("BIG-0601", Assert.Single(Labels(beyond)).Serial);
        Assert.Contains("Part 1 of 2: labels 1 to 600 of 601. Print each part.", first, StringComparison.Ordinal);
        Assert.Contains("href=\"/admin/battery-ids/labels?release=rel-1&amp;part=2\"", first, StringComparison.Ordinal);
        Assert.Contains("Part 2 of 2: labels 601 to 601 of 601. Print each part.", second, StringComparison.Ordinal);
        Assert.DoesNotContain("Part 1 of 1", await PageAsync(site, "/admin/battery-ids/labels?q=BIG-0001"), StringComparison.Ordinal);
    }
}
