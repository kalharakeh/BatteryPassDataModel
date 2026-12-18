using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Demo;

/// <summary>
/// Package DD: a real record whose file has the same bytes as a demo document shares the demo's stored file. Clearing
/// the demo data removes the demo's records but keeps the file the real record still uses.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class ClearDemoDataSharedFileTests(MongoFixture mongo)
{
    [Fact]
    public async Task ClearingTheDemoData_ShouldKeepAStoredFileARealRecordShares()
    {
        using var rig = await DemoRig.StartAsync(mongo);
        await rig.Demo.SeedAsync(DemoRig.Who);
        var store = rig.Services.GetRequiredService<DocumentStore>();
        var demo = (await rig.Database.GetCollection<DppDocument>(DocumentStore.Records).Find(document => document.Property == "dismantlingInformation").ToListAsync()).First();
        var bytes = await store.DownloadAsync(demo);
        var pages = rig.Services.GetRequiredService<ProductDataPages>();
        var familyId = await pages.CreateFamilyAsync(DemoRig.Who, "Real family");
        var modelId = (await pages.CreateModelAsync(DemoRig.Who, familyId, "Real model"))!;

        var real = await rig.Services.GetRequiredService<DocumentService>().UploadAsync(ChangeSender.Team(DemoRig.Who), TargetKind.Model, modelId, "dismantlingInformation", new DocumentUpload("dismantling.pdf", bytes));
        Assert.Null(real.Problem);
        Assert.Equal(demo.FileId, real.Document!.FileId);

        await rig.Demo.ClearAsync(DemoRig.Who);

        Assert.Null(await store.GetAsync(demo.Id));
        Assert.Equal(bytes, await store.DownloadAsync((await store.GetAsync(real.Document.Id))!));
        Assert.Equal(1, await rig.Count($"{DocumentStore.Bucket}.files"));
    }
}
