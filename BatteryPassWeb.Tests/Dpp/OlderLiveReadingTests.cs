using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Api;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;
using BatteryPassWeb.Services;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package ET, the manager's fix (11 Dec 2026): a live reading measured before the saved one (an export uploaded late)
/// goes into the history but doesn't replace the battery's current value, on every route (page upload, API, feed), as
/// the histograms already do. State of charge (#63), the combined cycles (#83) and the charging and discharging cycles
/// (E23, E24). Equal times: the later save wins, as before. "Check before saving" says so in plain words.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class OlderLiveReadingTests(MongoFixture mongo)
{
    private static readonly Reader Team = Reader.With("team", ReaderRole.Team);

    private static Dictionary<string, JsonNode?> Values(string property, int value) => new(StringComparer.Ordinal) { [property] = value };

    private static async Task<SaveResult> WriteAsync(PublicationRig rig, string property, int value, DateTime measuredAt)
    {
        var pack = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!;
        return await BatteryApiTests.Api(rig).WriteLiveValuesAsync(PublicationTesting.Team, pack, Values(property, value), measuredAt, preview: false);
    }

    private static async Task<AttributeValue> StoredAsync(PublicationRig rig, string property) =>
        (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values[property];

    private static int Number(JsonNode node) => node is JsonObject soc ? soc["percentageValue"]!.GetValue<int>() : node.GetValue<int>();

    [Theory]
    [InlineData("stateOfChargeSoC")]
    [InlineData(AttributeCatalog.FullCycles)]
    [InlineData(AttributeCatalog.ChargingCycles)]
    [InlineData(AttributeCatalog.DischargingCycles)]
    public async Task AnOlderReading_ShouldGoIntoTheHistory_WithoutReplacingTheCurrentValue(string property)
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var now = rig.Clock.GetUtcNow().UtcDateTime;
        Assert.True((await WriteAsync(rig, property, 76, now.AddMinutes(-30))).Saved);

        var late = await WriteAsync(rig, property, 71, now.AddHours(-1));

        var key = Assert.Single(late.Keys);
        Assert.Equal(KeyOutcome.HistoryOnly, key.Outcome);
        Assert.Equal(SavePipeline.OlderThanSaved(now.AddMinutes(-30)), key.Message);
        Assert.StartsWith("Older than the saved reading (", key.Message, StringComparison.Ordinal);
        Assert.EndsWith("): kept in the history only", key.Message, StringComparison.Ordinal);
        Assert.False(late.Saved); // nothing replaced
        var stored = await StoredAsync(rig, property);
        Assert.Equal((76, now.AddMinutes(-30)), (Number(stored.Value!), stored.GeneratedAtUtc));
        var history = (await BatteryApiTests.Api(rig).HistoryAsync(Team, rig.PackId, 24)).Where(entry => entry.Attribute.Property == property).ToArray();
        Assert.Equal([(76, now.AddMinutes(-30)), (71, now.AddHours(-1))], history.Select(entry => (Number(entry.Value), entry.MeasuredAtUtc)));
    }

    [Fact]
    public async Task AReadingOfTheSameTime_ShouldReplaceIt_AsBefore()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var at = rig.Clock.GetUtcNow().UtcDateTime.AddMinutes(-30);
        await WriteAsync(rig, "stateOfChargeSoC", 76, at);

        var again = await WriteAsync(rig, "stateOfChargeSoC", 71, at);

        Assert.Equal(KeyOutcome.Saved, Assert.Single(again.Keys).Outcome);
        Assert.Equal(71, Number((await StoredAsync(rig, "stateOfChargeSoC")).Value!));
    }

    [Fact]
    public async Task OnlyTheOlderValues_ShouldStayOut_TheOthersOfTheSameReadingAreSaved()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var now = rig.Clock.GetUtcNow().UtcDateTime;
        await WriteAsync(rig, "stateOfChargeSoC", 76, now.AddMinutes(-10));
        var pack = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!;

        var result = await BatteryApiTests.Api(rig).WriteLiveValuesAsync(PublicationTesting.Team, pack,
            new Dictionary<string, JsonNode?>(StringComparer.Ordinal) { ["stateOfChargeSoC"] = 71, [AttributeCatalog.ChargingCycles] = 500 }, now.AddHours(-1), preview: false);

        Assert.True(result.Saved);
        Assert.Equal(KeyOutcome.HistoryOnly, result.Keys.Single(key => key.Key == "stateOfChargeSoC").Outcome);
        Assert.Equal(KeyOutcome.Saved, result.Keys.Single(key => key.Key == AttributeCatalog.ChargingCycles).Outcome);
        Assert.Equal(500, Number((await StoredAsync(rig, AttributeCatalog.ChargingCycles)).Value!));
        Assert.Equal(76, Number((await StoredAsync(rig, "stateOfChargeSoC")).Value!));
    }

    [Fact]
    public async Task APreview_ShouldSaySo_AndWriteNothing()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var now = rig.Clock.GetUtcNow().UtcDateTime;
        await WriteAsync(rig, "stateOfChargeSoC", 76, now.AddMinutes(-10));
        var pack = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!;

        var preview = await BatteryApiTests.Api(rig).WriteLiveValuesAsync(PublicationTesting.Team, pack, Values("stateOfChargeSoC", 71), now.AddHours(-1), preview: true);

        Assert.Equal(KeyOutcome.HistoryOnly, Assert.Single(preview.Keys).Outcome);
        Assert.Single(await BatteryApiTests.Api(rig).HistoryAsync(Team, rig.PackId, 24), entry => entry.Attribute.Number == 63);
    }

    [Fact]
    public async Task ALateUpload_ShouldSaySoInTheCheck_AndKeepTheNewerValue()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var now = rig.Clock.GetUtcNow().UtcDateTime;
        await WriteAsync(rig, "stateOfChargeSoC", 76, now.AddMinutes(-10));
        var file = UploadServiceTests.File(UploadServiceTests.Entry(UploadServiceTests.Serial(rig), """{ "stateOfChargeSoC": 71 }""",
            now.AddHours(-1).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture)));

        var check = await UploadServiceTests.Run(rig, PublicationTesting.Team, file, preview: true);
        var report = await UploadServiceTests.Run(rig, PublicationTesting.Team, file);

        var checkedValue = Assert.Single(Assert.Single(check.Batteries).Values);
        Assert.Equal(KeyOutcome.HistoryOnly, checkedValue.Outcome);
        Assert.Equal(SavePipeline.OlderThanSaved(now.AddMinutes(-10)), checkedValue.Message);
        Assert.Equal(KeyOutcome.HistoryOnly, Assert.Single(Assert.Single(report.Batteries).Values).Outcome);
        Assert.Equal(76, Number((await StoredAsync(rig, "stateOfChargeSoC")).Value!));
        Assert.Equal(2, (await BatteryApiTests.Api(rig).HistoryAsync(Team, rig.PackId, 24)).Count(entry => entry.Attribute.Number == 63));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheCheckAndTheUploadsReport_ShouldSayItInPlainWords(bool preview)
    {
        var message = SavePipeline.OlderThanSaved(new DateTime(2026, 12, 11, 14, 44, 0, DateTimeKind.Utc));

        Assert.Equal(message, UploadPages.ResultWords(KeyOutcome.HistoryOnly, message, preview, kept: false));
        Assert.Equal(preview ? "Will be saved" : "Saved", UploadPages.ResultWords(KeyOutcome.Saved, string.Empty, preview, kept: false));
    }

    [Fact]
    public async Task TheBatterysChangeLog_ShouldShowTheReading_AsKeptInTheHistoryOnly()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var now = rig.Clock.GetUtcNow().UtcDateTime;
        await WriteAsync(rig, "stateOfChargeSoC", 76, now.AddMinutes(-10));
        await WriteAsync(rig, "stateOfChargeSoC", 71, now.AddHours(-1));

        var events = await new ApplicationAuditService(rig.Context).ListEntityEventsAsync(SavePipeline.AuditEventType, "dpp-pack", rig.PackId, now.AddDays(-1));
        var key = events[0]["metadata"]["keys"].AsBsonArray.Single().AsBsonDocument;

        Assert.Equal(nameof(KeyOutcome.HistoryOnly), key["outcome"].AsString);
        Assert.Contains("71", key["value"].AsString, StringComparison.Ordinal);
        Assert.Equal(now.AddHours(-1), DateTime.Parse(key["generatedAt"].AsString, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal));
    }

    /// <summary>Through the API's live values action with a write token (the shared review: not the source text).</summary>
    [Fact]
    public async Task TheApi_ShouldCallItHistory_AndAnswer200()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var token = (await DppApiWritingTests.TokensAsync(rig))["north-write"];
        var now = rig.Clock.GetUtcNow().UtcDateTime;
        string Body(int soc, DateTime measured) =>
            $$"""{ "measuredAt": "{{measured.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture)}}", "values": { "stateOfChargeSoC": {{soc}} } }""";
        async Task<System.Text.Json.JsonElement> PostAsync(string body)
        {
            var answer = Assert.IsType<Microsoft.AspNetCore.Mvc.ObjectResult>(await DppApiControllerTests.Controller(rig, token)
                .WriteLiveValues(UploadServiceTests.Serial(rig), System.Text.Json.JsonDocument.Parse(body).RootElement.Clone(), false, CancellationToken.None));
            Assert.Equal(200, answer.StatusCode);
            return DppApiControllerTests.Json(answer);
        }

        var first = await PostAsync(Body(76, now.AddMinutes(-30)));
        var late = await PostAsync(Body(71, now.AddHours(-1)));

        Assert.Equal("Live values saved.", first.GetProperty("message").GetString());
        Assert.Equal(BatteryPassWeb.Controllers.DppApiController.OlderOnly, late.GetProperty("message").GetString());
        var key = Assert.Single(late.GetProperty("data").GetProperty("values").EnumerateArray().ToArray());
        Assert.Equal(("stateOfChargeSoC", "history"), (key.GetProperty("key").GetString(), key.GetProperty("outcome").GetString()));
        Assert.Equal(SavePipeline.OlderThanSaved(now.AddMinutes(-30)), key.GetProperty("message").GetString());
        Assert.False(late.GetProperty("data").GetProperty("saved").GetBoolean());
        Assert.Equal(76, Number((await StoredAsync(rig, "stateOfChargeSoC")).Value!));
    }

    [Fact]
    public async Task TheUploadsSummary_ShouldNameTheOlderReadings_NotSayZeroValuesSaved()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var now = rig.Clock.GetUtcNow().UtcDateTime;
        await WriteAsync(rig, "stateOfChargeSoC", 76, now.AddMinutes(-10));
        string At(DateTime time) => time.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);

        var older = await UploadServiceTests.Run(rig, PublicationTesting.Team, UploadServiceTests.File(UploadServiceTests.Entry(UploadServiceTests.Serial(rig), """{ "stateOfChargeSoC": 71 }""", At(now.AddHours(-1)))));
        var mixed = await UploadServiceTests.Run(rig, PublicationTesting.Team, UploadServiceTests.File(UploadServiceTests.Entry(UploadServiceTests.Serial(rig), """{ "stateOfChargeSoC": 70, "numberOfChargingCycles": 1300 }""", At(now.AddMinutes(-20)))));

        Assert.Equal("1 value kept in the history only: older than the saved reading.", UploadPages.SavedWords(older));
        var words = UploadPages.SavedWords(mixed);
        Assert.StartsWith("Saved: 1 value. 1 value kept in the history only: older than the saved reading.", words, StringComparison.Ordinal);
    }
}
