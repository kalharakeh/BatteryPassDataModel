using System.Text.Json.Nodes;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// R13 (E6a): the account rig with two published batteries of customer North (the seed battery and a second one), on a
/// clock the test moves: 7 Dec 2026, 11:00 in Stockholm.
/// </summary>
internal sealed class GuestRig(AccountRig accounts, MutableTimeProvider clock, string named, string other) : IDisposable
{
    public static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-12-07T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
    public const string Guest = "guest.person@example.test";

    public AccountRig Accounts { get; } = accounts;
    public MutableTimeProvider Clock { get; } = clock;

    /// <summary>The battery the grants name.</summary>
    public string Named { get; } = named;

    /// <summary>Another published battery of North, never named.</summary>
    public string Other { get; } = other;

    public GuestGrants Grants => Accounts.Services.GetRequiredService<GuestGrants>();
    public DppReaders Readers => Accounts.Services.GetRequiredService<DppReaders>();
    public PassportPages Passports => Accounts.Services.GetRequiredService<PassportPages>();
    public DppStore Store => Accounts.Services.GetRequiredService<DppStore>();

    public static async Task<GuestRig> StartAsync(MongoFixture mongo)
    {
        var clock = new MutableTimeProvider(Start);
        var accounts = await AccountRig.StartAsync(mongo, clock: clock);
        var store = accounts.Services.GetRequiredService<DppStore>();
        await accounts.Clusters.AuthoriseAsync("north");
        await accounts.Clusters.AuthoriseAsync("south");

        var seed = DppTestSeed.Load();
        await store.InsertAsync(new BatteryFamily { Id = seed.Sources.Model.FamilyId, Name = "Test battery family" });
        await store.InsertAsync(seed.Sources.Model);
        await store.InsertAsync(seed.Sources.Site);
        await store.InsertAsync(seed.Sources.Batch);
        await store.InsertAsync(seed.Sources.Operator);
        await store.InsertAsync(seed.Sources.Version!);
        seed.Sources.Pack.ClusterId = "north";
        await store.InsertAsync(seed.Sources.Pack);

        var second = DppTestSeed.Load().Sources.Pack;
        var other = new BatteryPack
        {
            Id = "pack-second-battery",
            BatchId = second.BatchId,
            OperatorId = second.OperatorId,
            ClusterId = "north",
            Values = second.Values,
            SoftwareVersionId = second.SoftwareVersionId,
        };
        other.Values["batterySerialNumber"] = Text("VPC8C05-6790");
        other.Values["uniqueProductIdentifier"] = Text("urn:test:battery-second");
        await store.InsertAsync(other);

        var publication = accounts.Services.GetRequiredService<PublicationService>();
        Assert.Null((await publication.PublishAsync(PublicationTesting.Team, seed.Sources.Pack.Id)).Problem);
        Assert.Null((await publication.PublishAsync(PublicationTesting.Team, other.Id)).Problem);
        return new GuestRig(accounts, clock, seed.Sources.Pack.Id, other.Id);
    }

    private static AttributeValue Text(string text) => new() { Value = JsonValue.Create(text), GeneratedAtUtc = Start.UtcDateTime, Source = "team" };

    /// <summary>The guest-access actions, as <paramref name="email"/> (a cluster admin's sign-in gives both roles; the team's "admin").</summary>
    public GuestAccessController As(string email, params string[] roles) =>
        AccountRig.With(
            new GuestAccessController(
                Grants,
                Readers,
                Accounts.Services.GetRequiredService<DemoBoundary>(),
                Store,
                Accounts.Clusters,
                Accounts.Access,
                Accounts.Auth),
            AccountRig.Person(email, roles.Length == 0 ? [AccessControlService.RoleNormalUser, AccessControlService.RoleClusterAdmin] : roles));

    /// <summary>Sets the form the next action reads; a key may come more than once (the batteries).</summary>
    public static T Form<T>(T controller, params (string Key, string Value)[] fields) where T : Microsoft.AspNetCore.Mvc.Controller
    {
        controller.HttpContext.Request.Form = new FormCollection(fields
            .GroupBy(field => field.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => new StringValues(group.Select(field => field.Value).ToArray()), StringComparer.Ordinal));
        return controller;
    }

    /// <summary>North's admin gives <paramref name="email"/> access to the named battery until <paramref name="endDate"/>.</summary>
    public async Task<GuestAccessController> GrantAsync(string email = Guest, string endDate = "2026-12-20", string? pack = null, string by = AccountRig.NorthAdmin, string cluster = "north")
    {
        var page = Form(by == AccountRig.Team ? As(by, AccessControlService.RoleAdmin) : As(by), ("name", "Guest Person"), ("email", email), ("clusterId", cluster), ("packId", pack ?? Named), ("endDate", endDate));
        await page.Grant(CancellationToken.None);
        return page;
    }

    /// <summary>The guest as a reader, from their sign-in, as every page reads them.</summary>
    public Task<Reader> GuestReaderAsync(string email = Guest) =>
        Readers.ForAsync(AccountRig.Person(email, AccessControlService.RoleNormalUser));

    /// <summary>Whether the reader sees the battery's purchaser data on its detail page.</summary>
    public async Task<bool> SeesPurchaserDataAsync(Reader reader, string packId)
    {
        var version = (await Store.GetActiveVersionAsync(packId))!;
        var page = await Passports.DetailAsync(reader, version.DigitalProductPassportId);
        Assert.NotNull(page);
        return page.Audiences.Any(section => section.Values.Count > 0);
    }

    public void Dispose() => Accounts.Dispose();
}
