using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// R06 (E6b): #13, the third party service provider. A new battery starts with the app's provider filled in (the owner, 7
/// Dec 2026); a battery whose #13 says "None" keeps it and can still be published, and its page gives a soft hint.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class ServiceProviderHintTests(MongoFixture mongo)
{
    [Fact]
    public async Task TheCreateBatteryPage_ShouldStartWithTheProviderFilledIn()
    {
        var rig = await PublicationTesting.RigAsync(mongo).WithClustersAsync();

        var page = await BatteryTesting.Pages(rig).NewAsync();

        var field = page.Values.Sections.SelectMany(section => section.Fields).Single(field => field.Attribute.Number == 13);
        Assert.Contains(PackCreationService.DefaultServiceProvider, field.Texts.Values);
    }

    [Theory]
    [InlineData("None")]
    [InlineData(" none ")]
    [InlineData("None (self-hosted by Scania Industrial Batteries)")]
    public async Task ABatteryWhoseProviderSaysNone_ShouldShowTheSoftHint(string provider)
    {
        var rig = await PublicationTesting.RigAsync(mongo).WithClustersAsync();
        await SetProviderAsync(rig, provider);

        var page = await BatteryTesting.Pages(rig).BatteryAsync(rig.PackId);

        Assert.Equal(BatteryPages.ServiceProviderHintWords, page!.ServiceProviderHint);
        Assert.Equal(
            "The EU asks for the provider who keeps a back-up copy of the passport; Scania Industrial Batteries keeps it.",
            BatteryPages.ServiceProviderHintWords);
    }

    [Fact]
    public async Task ABatteryWithAProvider_ShouldShowNoHint()
    {
        var rig = await PublicationTesting.RigAsync(mongo).WithClustersAsync();
        await SetProviderAsync(rig, "Other Hosting AB");

        var page = await BatteryTesting.Pages(rig).BatteryAsync(rig.PackId);

        Assert.Null(page!.ServiceProviderHint);
    }

    [Fact]
    public async Task None_ShouldStillBePublished()
    {
        var rig = await PublicationTesting.RigAsync(mongo).WithClustersAsync();
        await SetProviderAsync(rig, "None");

        var result = await rig.Publication.PublishAsync(PublicationTesting.Team, rig.PackId);

        Assert.Null(result.Problem);
    }

    [Fact]
    public void TheBatteryPage_ShouldShowTheHintUnderItsValues()
    {
        var view = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Batteries", "Battery.cshtml"));

        Assert.Contains("@if (Model.ServiceProviderHint is { } providerHint)", view, StringComparison.Ordinal);
        Assert.True(
            view.IndexOf("Model.ServiceProviderHint", StringComparison.Ordinal) > view.IndexOf("_RecordEditor.cshtml\", Model.Editor)", StringComparison.Ordinal),
            "the hint follows the values editor");
    }

    private static Task SetProviderAsync(PublicationRig rig, string provider) =>
        rig.Store.SetValuesAsync<BatteryPack>(
            rig.PackId,
            new Dictionary<string, AttributeValue>
            {
                [PackCreationService.ServiceProviderKey] = new() { Value = JsonValue.Create(provider), GeneratedAtUtc = DateTime.UtcNow, Source = "team" },
            },
            []);
}
