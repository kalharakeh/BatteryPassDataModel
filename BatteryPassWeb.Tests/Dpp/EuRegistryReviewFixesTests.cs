using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package R4, review fixes to R4c: a first line that is a battery's isn't taken for a header, a save by the paste never
/// overwrites a record made a moment before, a comma-separated line with more than two parts isn't cut, only https, http
/// and urn IDs are taken, and an old ID that is kept as it is may stay while the day changes.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class EuRegistryReviewFixesTests(MongoFixture mongo)
{
    private const string Who = "team@example.com";
    private const string Item = "UN778474481-VPC8C05-00001";
    private const string Upi = "https://www.sib-scania-eubp.eu/25S/" + Item;

    [Theory]
    [InlineData(Item + ",EU-REG-1")]
    [InlineData(Upi + ",EU-REG-1")]
    [InlineData(Item + ";EU-REG-1")]
    public void AFirstLineWithABatteryIdAndABadRegistryId_ShouldBeListedNotUsed_NotTakenForAHeader(string first)
    {
        var lines = RegistryIdPaste.Parse(first + "\n");

        var line = Assert.Single(lines);
        Assert.Equal((1, RegistryIdPaste.NotAUri), (line.Number, line.Problem));
        Assert.EndsWith(Item, line.Upi, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("UPI,Registry ID")]
    [InlineData("uniqueProductIdentifier;uniqueRegistryIdentifier")]
    [InlineData("Battery ID\tURI")]
    [InlineData("UPI,URI")]
    public void AFirstLineOfColumnNames_ShouldStillBeSkipped(string header)
    {
        var lines = RegistryIdPaste.Parse($"{header}\n{Upi},https://registry.example/ids/1\n");

        var line = Assert.Single(lines);
        Assert.Equal((2, Upi, null), (line.Number, line.Upi, line.Problem));
    }

    [Fact]
    public void ACommaLineWithMoreThanTwoParts_ShouldNotBeCut_ButListedNotUsed()
    {
        var lines = RegistryIdPaste.Parse($"{Upi},https://registry.example/ids/a,b\n{Upi},https://registry.example/ids/1,\n{Upi}\thttps://registry.example/ids/a,b\n{Upi};https://registry.example/ids/2;extra\n");

        Assert.Equal(RegistryIdPaste.MoreThanTwoParts, lines[0].Problem);
        Assert.Null(lines[0].RegistryId); // not cut to "…/ids/a"
        Assert.Null(lines[1].Problem); // a trailing comma is no third part
        Assert.Equal("https://registry.example/ids/1", lines[1].RegistryId);
        Assert.Equal(("https://registry.example/ids/a,b", null), (lines[2].RegistryId, lines[2].Problem)); // tab keeps the comma
        Assert.Equal(("https://registry.example/ids/2", null), (lines[3].RegistryId, lines[3].Problem)); // semicolon: extra columns ignored as before
    }

    [Theory]
    [InlineData("https://registry.example/ids/1", true)]
    [InlineData("HTTPS://registry.example/ids/1", true)]
    [InlineData("http://registry.example/ids/1", true)]
    [InlineData("urn:eu:dpp:registry:0001", true)]
    [InlineData("URN:eu:dpp:1", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("data:text/html,x", false)]
    [InlineData("ftp://registry.example/ids/1", false)]
    [InlineData("file:///c:/ids/1", false)]
    [InlineData("mailto:a@b.example", false)]
    [InlineData("did:web:registry.example:0001", false)]
    public void ARegistryId_ShouldBeAnHttpsHttpOrUrnAddress(string text, bool expected) =>
        Assert.Equal(expected, RegistryIdPaste.IsRegistryId(text));

    [Fact]
    public async Task TheSingleForm_ShouldRefuseOtherSchemes()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);

        Assert.Equal(RegistryIdPaste.TypeAnId, await BatteryTesting.Pages(rig).RecordRegistryAsync(Who, rig.PackId, "2026-11-02", "javascript:alert(1)"));
        Assert.Null((await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Registry);
    }

    [Fact]
    public async Task AnOldIdKeptAsItIs_ShouldAllowTheDayToChange_ButAChangedIdMustBeAUri()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var pages = BatteryTesting.Pages(rig);
        await rig.Store.SetRegistryAsync(rig.PackId, new RegistryRecord { RegisteredOn = "2026-11-02", RegistrationId = "EU-REG-0001", RecordedBy = Who, RecordedAtUtc = DateTime.UtcNow });

        Assert.Equal(RegistryIdPaste.TypeAnId, await pages.RecordRegistryAsync(Who, rig.PackId, "2026-11-03", "EU-REG-0002")); // a changed ID must be a URI
        Assert.Equal("2026-11-02", (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Registry!.RegisteredOn);

        Assert.Null(await pages.RecordRegistryAsync(Who, rig.PackId, "2026-11-03", " EU-REG-0001 ")); // the same ID, only the day changes
        var record = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Registry!;
        Assert.Equal(("2026-11-03", "EU-REG-0001"), (record.RegisteredOn, record.RegistrationId));

        Assert.Null(await pages.RecordRegistryAsync(Who, rig.PackId, "2026-11-03", "https://registry.example/ids/1")); // corrected to a URI
        Assert.Equal("https://registry.example/ids/1", (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Registry!.RegistrationId);
    }

    [Fact]
    public async Task ANewBattery_ShouldNotTakeAnOldNonUriIdWhenNothingIsStoredYet()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);

        Assert.Equal(RegistryIdPaste.TypeAnId, await BatteryTesting.Pages(rig).RecordRegistryAsync(Who, rig.PackId, "2026-11-03", "EU-REG-0001"));
    }

    [Fact]
    public async Task TheConditionalSave_ShouldSetOnlyABatteryWithNoRecord_AndNeverOverwrite()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        RegistryRecord Record(string id) => new() { RegisteredOn = "2026-11-02", RegistrationId = id, RecordedBy = Who, RecordedAtUtc = DateTime.UtcNow };

        Assert.True(await rig.Store.SetRegistryIfNoneAsync(rig.PackId, Record("https://registry.example/ids/1")));
        Assert.False(await rig.Store.SetRegistryIfNoneAsync(rig.PackId, Record("https://registry.example/ids/2"))); // recorded a moment ago

        Assert.Equal("https://registry.example/ids/1", (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Registry!.RegistrationId);
        Assert.False(await rig.Store.SetRegistryIfNoneAsync("pack-missing", Record("https://registry.example/ids/3")));
    }
}
