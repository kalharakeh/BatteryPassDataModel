using System.Text.Json.Nodes;
using BatteryPassWeb.Configuration;
using BatteryPassWeb.Dpp;
using BatteryPassWeb.Dpp.Audit;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Forms;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using static BatteryPassWeb.Tests.Dpp.SoftwareVersionsHiddenTesting;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package SVS (decision 127): the setting DPP_SOFTWARE_VERSIONS, off when missing; the audit page's words while the
/// versions are hidden; turning the setting on later over data made while it was off; and the one-off step of SV1 with
/// the setting off.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class SoftwareVersionsSwitchTests(MongoFixture mongo)
{
    [Theory]
    [InlineData(null, null, false)]
    [InlineData("", null, false)]
    [InlineData("off", null, false)]
    [InlineData("nonsense", null, false)]
    [InlineData("on", null, true)]
    [InlineData(" ON ", null, true)]
    [InlineData("true", null, true)]
    [InlineData(null, "on", true)]
    [InlineData("off", "on", false)]
    public void TheSetting_ShouldBeOnOnlyWhenSetOn(string? setting, string? appSetting, bool on)
    {
        var values = new Dictionary<string, string?>();
        if (setting is not null)
        {
            values[SoftwareVersionsSwitch.Setting] = setting;
        }

        if (appSetting is not null)
        {
            values[SoftwareVersionsSwitch.ConfigurationKey] = appSetting;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();

        Assert.Equal(on, SoftwareVersionsSwitch.From(configuration).IsOn);
        Assert.Equal(on, Registered(configuration).IsOn);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("on", true)]
    public async Task TheAppsRegistration_ShouldBeOff_WhenTheSettingIsMissing_AndReachTheServices(string? setting, bool on)
    {
        var values = new Dictionary<string, string?>();
        if (setting is not null)
        {
            values[SoftwareVersionsSwitch.Setting] = setting;
        }

        using var rig = await Demo.DemoRig.StartAsync(mongo, configuration: new ConfigurationBuilder().AddInMemoryCollection(values).Build());

        Assert.Equal("DPP_SOFTWARE_VERSIONS", SoftwareVersionsSwitch.Setting);
        Assert.Equal(on, rig.Services.GetRequiredService<SoftwareVersionsSwitch>().IsOn);
        Assert.Equal(on, rig.Services.GetRequiredService<RecordEditor>().SoftwareVersions.IsOn);
        Assert.Equal(on, rig.Services.GetRequiredService<PackCreationService>().SoftwareVersions.IsOn);
        Assert.Equal(on, rig.Services.GetRequiredService<BatteryPassWeb.Dpp.Api.BatteryApi>().SoftwareVersions.IsOn);
        Assert.Equal(on, (await rig.Services.GetRequiredService<BatteryPages>().NewAsync()).ShowsSoftwareVersions);
        Assert.True(Registered(null).IsOn); // services built without any configuration (tests) keep SV1 as it is
    }

    [Fact]
    public async Task AnEditOfTheVersionsValues_ShouldReadAsTheModels_OnTheAuditPage_WhenHidden()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var form = await SoftwareVersionsHiddenModelPageTests.ShownFormAsync(rig, "model-test");
        form["v.initialRoundTripEnergyEfficiency"] = "91";
        await Controller(rig, form).SaveModel("model-test", confirmed: false, CancellationToken.None);
        var events = await new ApplicationAuditService(rig.Context).ListApplicationAuditEventsAsync(new ApplicationAuditFilter());

        var hidden = Assert.Single(await Audit(rig).DescribeAsync(events), line => line.EventType == SavePipeline.AuditEventType);
        var shown = Assert.Single(await Audit(rig, SoftwareVersionsSwitch.On).DescribeAsync(events), line => line.EventType == SavePipeline.AuditEventType);

        var model = rig.Seed.Sources.Model.Name;
        Assert.Contains($"of model {model}", hidden.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(hidden.Tags, tag => tag.Contains("oftware", StringComparison.Ordinal));
        Assert.DoesNotContain(hidden.Facts, fact => fact.Detail.Contains("oftware", StringComparison.Ordinal));
        Assert.Contains("of software version 01.32.07", shown.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheDemoResetAndClear_ShouldNameNoSoftwareVersion_WhenHidden(bool on)
    {
        var values = new Dictionary<string, string?>();
        if (on)
        {
            values[SoftwareVersionsSwitch.Setting] = "on";
        }

        using var rig = await Demo.DemoRig.StartAsync(mongo, configuration: new ConfigurationBuilder().AddInMemoryCollection(values).Build());

        var reset = await rig.Demo.ResetAsync(Demo.DemoRig.Who);
        var cleared = await rig.Demo.ClearAsync(Demo.DemoRig.Who);
        var events = await new ApplicationAuditService(rig.Services.GetRequiredService<MongoContext>()).ListApplicationAuditEventsAsync(new ApplicationAuditFilter());
        var lines = await rig.Services.GetRequiredService<AuditLines>().DescribeAsync(events);

        Assert.True(await rig.Count(DppStore.SoftwareVersions) == 0, "the clear removes the demo's versions in both positions");
        var said = reset.Done.Concat(reset.Notes).Concat(cleared.Done).Concat(cleared.Notes).ToArray();
        Assert.Equal(on, said.Any(line => line.Contains("software version", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(on, lines.Any(line => line.Text.Contains("oftware version", StringComparison.Ordinal)));
        Assert.Equal(!on, lines.Any(line => line.EventType == ProductDataPages.CreatedEvent && line.Text.Contains(" set up the Performance and durability values of model ", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task TurningItOnLater_ShouldShowWhatWasMadeWhileHidden_WithNothingToPutRight()
    {
        var rig = await PublicationTesting.RigAsync(mongo).WithClustersAsync();
        var pages = Pages(rig);
        var modelId = (await pages.CreateModelAsync(Who, "family-test", "C7M-9", copyFromId: "model-test"))!;
        await rig.Store.DeleteAsync<SoftwareVersion>((await rig.Store.ListSoftwareVersionsAsync(modelId)).Single().Id); // a model made without a version
        var (batchId, _) = await pages.CreateBatchAsync(Who, modelId, 2026, rig.Seed.Sources.Site.Id);
        await rig.Store.SetValuesAsync<BatteryModel>(modelId, rig.Seed.Sources.Model.Values); // the rest of the model, as the seed fills it
        await rig.Store.SetModelAnswersAsync(modelId, true, true, true);
        await rig.Store.SetValuesAsync<ProductionBatch>(batchId!, rig.Seed.Sources.Batch.Values);
        var form = await SoftwareVersionsHiddenModelPageTests.ShownFormAsync(rig, modelId);
        foreach (var (name, text) in PageTesting.ShownForm(TargetKind.Version, (await rig.Store.GetAsync<SoftwareVersion>(DppTestSeed.VersionId))!.Values))
        {
            form[name] = text; // the seed model's Performance values, typed on the new model's page
        }

        Assert.IsType<Microsoft.AspNetCore.Mvc.RedirectResult>(await Controller(rig, form).SaveModel(modelId, confirmed: false, CancellationToken.None));
        var (created, _) = await Batteries(rig).CreateAsync(Who, batchId, rig.Seed.Sources.Operator.Id, null, name => name == BatteryTesting.Field("batterySerialNumber") ? "VPC9-8101" : null);
        await rig.Store.SetValuesAsync<BatteryPack>(created.Pack!.Id, rig.Seed.Sources.Pack.Values
            .Where(entry => entry.Key is not ("uniqueProductIdentifier" or "batteryStatus" or "informationOnAccidents" or "batterySerialNumber"))
            .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal));
        var published = await rig.Publication.PublishAsync(PublicationTesting.Team, created.Pack.Id);
        Assert.True(published.Problem is null, string.Join(" | ", (await rig.Publication.CheckAsync(created.Pack.Id))!.Blocking));
        var passport = (await rig.Store.GetActiveVersionAsync(created.Pack.Id))!;

        var family = (await Pages(rig, SoftwareVersionsSwitch.On).FamilyAsync("family-test", modelId))!;
        var battery = (await Batteries(rig, SoftwareVersionsSwitch.On).BatteryAsync(created.Pack.Id))!;
        var check = await rig.Publication.ReconcileAsync("test");

        var row = Assert.Single(family.SoftwareVersions);
        Assert.Equal((SoftwareVersionStep.Number, 1, 0), (row.Version.Number, row.Packs, row.Missing));
        Assert.True(battery.ShowsSoftwareVersion);
        Assert.Equal(row.Version.Id, battery.Sources.Version!.Id);
        Assert.Empty(battery.Publication.Missing);
        Assert.Equal((0, 0), (check.Marked, check.Archived));
        Assert.Equal(passport.Number, (await rig.Store.GetActiveVersionAsync(created.Pack.Id))!.Number);
        Assert.Null(await rig.Publication.WaitingAsync(created.Pack.Id));
    }

    [Fact]
    public async Task TheOneOffStep_ShouldLeaveEachModelsPerformanceValuesOnItsPage_WhenHidden()
    {
        var (rig, _, _) = await SoftwareVersionStepTests.OldDatabaseAsync(mongo);
        using var _ = rig;
        await SoftwareVersionStepTests.ToTheShapeBeforeSV1Async(rig);
        var before = (await rig.Store.ListAsync<BatteryModel>()).ToDictionary(model => model.Id, model => model.Values.Where(entry => RecordEditor.IsVersionProperty(entry.Key)).ToDictionary(entry => entry.Key, entry => entry.Value.Value!.ToJsonString()));
        var publication = rig.Services.GetRequiredService<PublicationService>();

        await rig.Store.EnsureIndexesAsync(); // the app's start: the one-off step
        var pages = HiddenPages(rig);

        foreach (var model in await rig.Store.ListAsync<BatteryModel>())
        {
            Assert.DoesNotContain(model.Values.Keys, RecordEditor.IsVersionProperty);
            var page = (await pages.FamilyAsync(model.FamilyId, model.Id))!;
            Assert.False(page.ShowsSoftwareVersions);
            var shown = page.ModelEditor!.Sections.Single(section => section.Title == "Performance and durability").Fields
                .Where(field => field.HasValue)
                .Select(field => field.Attribute.Property)
                .Order();
            Assert.Equal(before[model.Id].Keys.Order(), shown);
        }

        Assert.All(await rig.Store.ListAsync<BatteryPack>(), pack => Assert.NotNull(pack.SoftwareVersionId));
        foreach (var pack in await rig.Store.ListAsync<BatteryPack>())
        {
            Assert.DoesNotContain(PublicationService.NoSoftwareVersion, (await publication.CheckAsync(pack.Id))!.Blocking);
        }
    }

    private static SoftwareVersionsSwitch Registered(IConfiguration? configuration)
    {
        var services = new ServiceCollection();
        if (configuration is not null)
        {
            services.AddSingleton(configuration);
        }

        services.AddDpp();
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<SoftwareVersionsSwitch>();
    }

    /// <summary>The model pages of a demo rig as the app builds them with the setting off.</summary>
    private static ProductDataPages HiddenPages(Demo.DemoRig rig)
    {
        var services = rig.Services;
        var editor = new RecordEditor(
            services.GetRequiredService<AttributeForms>(),
            services.GetRequiredService<SavePipeline>(),
            rig.Store,
            services.GetRequiredService<DocumentStore>(),
            services.GetRequiredService<PublicationService>(),
            services.GetRequiredService<DppLinks>(),
            SoftwareVersionsSwitch.Off);
        return new ProductDataPages(
            rig.Store,
            editor,
            services.GetRequiredService<DocumentStore>(),
            services.GetRequiredService<ApplicationAuditService>(),
            services.GetRequiredService<IOptions<BatteryPassOptions>>(),
            TimeProvider.System,
            services.GetRequiredService<PublicationService>());
    }
}
