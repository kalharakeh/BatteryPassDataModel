using System.Text.Json;
using BatteryPassWeb.Configuration;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Finding U19, first half (decision 138, point 4): when a hand-over is asked, each admin of the receiving cluster gets an
/// e-mail through the owner's Power Automate flow, <c>kind: "hand-over"</c>, with the battery, the sending cluster's name
/// and the link to accept, and no password. A failed send doesn't stop the hand-over; the page says so.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class HandOverMailTests(MongoFixture mongo)
{
    private const string NorthAdmin = "north-admin@example.com";

    private const string SouthAdmin = "south-admin@example.com";

    private const string SouthAdminTwo = "South.Admin2@example.com";

    private const string SouthUser = "south-user@example.com";

    [Fact]
    public async Task TheFlowsBody_ShouldCarryTheHandOverFields_AndNoPassword()
    {
        var handler = new Handler(System.Net.HttpStatusCode.OK);
        var sender = Sender(handler);

        await sender.SendHandOverAsync(new HandOverMail(
            "south-admin@example.com", "South Admin", "VPC8C05-6788", "https://www.example.test/25S/UN1", "Customer North", "Customer South",
            DateTimeOffset.Parse("2026-12-14T09:30:00Z", System.Globalization.CultureInfo.InvariantCulture), "https://www.example.test/registry#waiting"));

        using var body = JsonDocument.Parse(handler.Body!);
        Assert.Equal(
            ["email", "appName", "kind", "name", "batterySerialNumber", "batteryId", "fromCluster", "toCluster", "askedOn", "acceptUrl"],
            body.RootElement.EnumerateObject().Select(property => property.Name));
        Assert.Equal("hand-over", body.RootElement.GetProperty("kind").GetString());
        Assert.Equal("2026-12-14", body.RootElement.GetProperty("askedOn").GetString());
        Assert.Equal("Customer North", body.RootElement.GetProperty("fromCluster").GetString());
        Assert.Equal("https://www.example.test/registry#waiting", body.RootElement.GetProperty("acceptUrl").GetString());
        Assert.False(body.RootElement.TryGetProperty("temporaryPassword", out _));
    }

    [Fact]
    public async Task TheFlowsRefusal_ShouldThrow_WhenItHasNoHandOverBranch()
    {
        var sender = Sender(new Handler(System.Net.HttpStatusCode.BadRequest));

        await Assert.ThrowsAsync<InvalidOperationException>(() => sender.SendHandOverAsync(new HandOverMail(
            "a@example.test", "A", "S", "I", "F", "T", DateTimeOffset.UnixEpoch, string.Empty)));
    }

    [Fact]
    public async Task AskingAHandOver_ShouldMailEachAdminOfTheReceivingCluster_AndNobodyElse()
    {
        var rig = await RigAsync();
        var mail = new RecordingSender();
        var sender = Controller(rig, NorthAdmin);

        await sender.HandOver(rig.PackId, BatteryTesting.South, BatteryTesting.South, HandOverTests.Service(rig), CancellationToken.None, Mailer(rig, mail));

        Assert.NotNull(await rig.Store.FindWaitingHandOverAsync(rig.PackId));
        Assert.Equal(
            new[] { SouthAdmin, SouthAdminTwo.ToLowerInvariant() }.Order(StringComparer.Ordinal),
            mail.Mails.Select(each => each.Email.ToLowerInvariant()).Order(StringComparer.Ordinal));
        var first = mail.Mails[0];
        Assert.Equal(("Customer North", "Customer South"), (first.FromCluster, first.ToCluster));
        Assert.Equal((await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Values["batterySerialNumber"].Value!.GetValue<string>(), first.BatterySerialNumber);
        Assert.Equal("https://bp.example.test/cluster-admin/batteries#waiting", first.AcceptUrl);
        Assert.Null(sender.TempData[BatteriesController.CardErrorKey]);
        Assert.Equal("Asked. The battery stays with you until Customer South accepts.", sender.TempData[BatteriesController.CardStatusKey]);
    }

    [Fact]
    public async Task AFailedSend_ShouldKeepTheHandOver_AndSaySoOnThePage()
    {
        var rig = await RigAsync();
        var sender = Controller(rig, NorthAdmin);

        await sender.HandOver(rig.PackId, BatteryTesting.South, BatteryTesting.South, HandOverTests.Service(rig), CancellationToken.None, Mailer(rig, new RecordingSender { Fails = true }));

        Assert.NotNull(await rig.Store.FindWaitingHandOverAsync(rig.PackId));
        Assert.Equal("Asked. The battery stays with you until Customer South accepts.", sender.TempData[BatteriesController.CardStatusKey]);
        Assert.Equal(ClusterBatteriesController.HandOverMailNotSent, sender.TempData[BatteriesController.CardErrorKey]);
    }

    [Fact]
    public async Task AFlowThatDoesNotAnswer_ShouldTimeOut_KeepTheHandOver_AndSaySoOnThePage()
    {
        var rig = await RigAsync();
        var controller = Controller(rig, NorthAdmin);
        var flow = new PowerAutomateEmailSender(
            Options.Create(new BatteryPassOptions { PowerAutomateResetWebhookUrl = "https://flow.example.test/hook" }),
            new HttpClient(new SilentHandler()),
            NullLogger<PowerAutomateEmailSender>.Instance) { HandOverTimeout = TimeSpan.FromMilliseconds(200) };
        Assert.Equal(TimeSpan.FromSeconds(10), new PowerAutomateEmailSender(Options.Create(new BatteryPassOptions()), new HttpClient(new SilentHandler()), NullLogger<PowerAutomateEmailSender>.Instance).HandOverTimeout);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        await controller.HandOver(rig.PackId, BatteryTesting.South, BatteryTesting.South, HandOverTests.Service(rig), CancellationToken.None, Mailer(rig, flow));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "the page waited for the flow");
        Assert.NotNull(await rig.Store.FindWaitingHandOverAsync(rig.PackId));
        Assert.Equal(ClusterBatteriesController.HandOverMailNotSent, controller.TempData[BatteriesController.CardErrorKey]);
    }

    [Fact]
    public async Task ADatabaseProblemWhilePreparingTheMail_ShouldSayItWasNotSent_NotThrow()
    {
        var rig = await RigAsync();
        var asked = await HandOverTests.Service(rig).AskAsync(ChangeSender.ClusterAdmin(NorthAdmin, BatteryTesting.North), rig.PackId, BatteryTesting.South, confirm: true);
        // The battery's record can't be read while the mail is prepared (after the hand-over is saved).
        await rig.Context.Database!.GetCollection<BsonDocument>(DppStore.Packs).UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("_id", rig.PackId), Builders<BsonDocument>.Update.Set(nameof(BatteryPack.Modules), "broken"));
        var mail = new RecordingSender();

        Assert.False(await Mailer(rig, mail).SendAsync(asked.HandOver!, "Customer South"));
        Assert.Empty(mail.Mails);
        Assert.NotNull(await rig.Store.GetAsync<HandOver>(asked.HandOver!.Id));
    }

    [Fact]
    public async Task AnUnconfiguredFlow_ShouldSayTheMailWasNotSent()
    {
        var rig = await RigAsync();
        var sender = Controller(rig, NorthAdmin);

        await sender.HandOver(rig.PackId, BatteryTesting.South, BatteryTesting.South, HandOverTests.Service(rig), CancellationToken.None, Mailer(rig, new RecordingSender { Configured = false }));

        Assert.NotNull(await rig.Store.FindWaitingHandOverAsync(rig.PackId));
        Assert.Equal(ClusterBatteriesController.HandOverMailNotSent, sender.TempData[BatteriesController.CardErrorKey]);
    }

    [Fact]
    public async Task NamingTheReceiver_ShouldMailNobody_WhenNotYetConfirmed()
    {
        var rig = await RigAsync();
        var mail = new RecordingSender();

        await Controller(rig, NorthAdmin).HandOver(rig.PackId, BatteryTesting.South, null, HandOverTests.Service(rig), CancellationToken.None, Mailer(rig, mail));

        Assert.Empty(mail.Mails);
    }

    private async Task<PublicationRig> RigAsync()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var clusters = new ClusterRepository(rig.Context);
        await clusters.UpsertClusterMembershipAsync(NorthAdmin, BatteryTesting.North, AccessControlService.RoleClusterAdmin);
        await clusters.UpsertClusterMembershipAsync(SouthAdmin, BatteryTesting.South, AccessControlService.RoleClusterAdmin);
        await clusters.UpsertClusterMembershipAsync(SouthAdminTwo, BatteryTesting.South, AccessControlService.RoleClusterAdmin);
        await clusters.UpsertClusterMembershipAsync(SouthUser, BatteryTesting.South, AccessControlService.RoleNormalUser);
        return rig;
    }

    /// <summary>A flow that never answers until the call gives up.</summary>
    private sealed class SilentHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK);
        }
    }

    private static PowerAutomateEmailSender Sender(HttpMessageHandler handler) =>
        new(Options.Create(new BatteryPassOptions { PowerAutomateResetWebhookUrl = "https://flow.example.test/hook" }), new HttpClient(handler), NullLogger<PowerAutomateEmailSender>.Instance);

    private static HandOverMailer Mailer(PublicationRig rig, IEmailSender mail) =>
        new(new ClusterRepository(rig.Context), rig.Store, Options.Create(new BatteryPassOptions { AppBaseUrl = "https://bp.example.test/" }), mail, NullLogger<HandOverMailer>.Instance);

    private static ClusterBatteriesController Controller(PublicationRig rig, string email)
    {
        var controller = new ClusterBatteriesController(ClusterBatteryPagesTests.Pages(rig), new DppReaders(new ClusterRepository(rig.Context)), UploadCheckTests.Pages(rig));
        var http = new DefaultHttpContext { User = TestAccounts.SignedIn(rig.Context, email, "member") };
        http.Request.Form = new FormCollection(new Dictionary<string, StringValues>());
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        controller.TempData = new TempDataDictionary(http, new NoTempData());
        return controller;
    }

    private sealed class NoTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
        }
    }

    private sealed class RecordingSender : IEmailSender
    {
        public List<HandOverMail> Mails { get; } = [];

        public bool Configured { get; init; } = true;

        public bool Fails { get; init; }

        public bool IsConfigured => Configured;

        public Task SendTemporaryPasswordAsync(string recipientEmail, string temporaryPassword, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SendHandOverAsync(HandOverMail mail, CancellationToken cancellationToken = default)
        {
            if (Fails)
            {
                throw new TaskCanceledException("the flow timed out");
            }

            Mails.Add(mail);
            return Task.CompletedTask;
        }
    }

    private sealed class Handler(System.Net.HttpStatusCode status) : HttpMessageHandler
    {
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status);
        }
    }
}
