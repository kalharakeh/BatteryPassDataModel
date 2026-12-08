using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using BatteryPassWeb.Configuration;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Demo;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit.Abstractions;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// R13 (E6a): a sweep over every route of the running app (from its route table, so a new route falls in without anyone
/// adding it), as a guest whose open grant names the battery. A guest reaches no admin page, no API answer and no
/// change that a visitor doesn't get as well; the battery's detail page answers them, as the control.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class GuestAccessRouteTests(MongoFixture mongo, ITestOutputHelper output)
{
    private const string Header = "X-Guest-User";
    private const string Cluster = "cluster-test";
    private const string Guest = "guest.sweep@example.test";
    private const string Password = "guest-sweep-password-1";

    [Fact]
    public async Task EveryRoute_ShouldGiveAGuestNothingBeyondTheNamedBatterysPages()
    {
        var context = mongo.NewContext();
        var store = new DppStore(context);
        await store.EnsureIndexesAsync();
        var seed = DppTestSeed.Load();
        await store.InsertAsync(new BatteryFamily { Id = seed.Sources.Model.FamilyId, Name = "Test battery family" });
        await store.InsertAsync(seed.Sources.Model);
        await store.InsertAsync(seed.Sources.Site);
        await store.InsertAsync(seed.Sources.Batch);
        await store.InsertAsync(seed.Sources.Operator);
        await store.InsertAsync(seed.Sources.Version!);
        await store.InsertAsync(seed.Sources.Pack);
        await using var app = Build(context);
        await app.StartAsync();
        var services = app.Services;
        var database = context.Database!;

        var clusters = services.GetRequiredService<ClusterRepository>();
        await clusters.UpsertClusterAsync(Cluster, "Real customer");
        await clusters.AuthoriseAsync(Cluster);
        var pack = seed.Sources.Pack;
        await store.SetPackClusterAsync(pack.Id, Cluster);
        Assert.Null((await services.GetRequiredService<PublicationService>().PublishAsync(PublicationTesting.Team, pack.Id)).Problem);
        await clusters.UpsertUserAsync(Guest, "Guest", [AccessControlService.RoleNormalUser], BCrypt.Net.BCrypt.HashPassword(Password, 4));
        var grants = services.GetRequiredService<GuestGrants>();
        await grants.AddAsync(new GuestGrant
        {
            Id = "grant-sweep",
            ClusterId = Cluster,
            Email = Guest,
            Name = "Guest",
            PackIds = [pack.Id],
            EndDate = GuestAccess.Today(DateTimeOffset.UtcNow).AddDays(30).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            GrantedBy = "team@example.test",
        }, "team@example.test");
        var version = (await store.GetActiveVersionAsync(pack.Id))!;
        var batteryId = pack.Values["uniqueProductIdentifier"].Value!.GetValue<string>();
        var serial = pack.Values["batterySerialNumber"].Value!.GetValue<string>();

        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"]).Select(method => (Method: method, endpoint.RoutePattern)))
            .Distinct()
            .OrderBy(route => route.Method == "GET" ? 0 : 1)
            .ThenBy(route => route.RoutePattern.RawText, StringComparer.Ordinal)
            .ToList();
        Assert.True(routes.Count > 50, $"only {routes.Count} routes found");
        Assert.Contains(routes, route => route.RoutePattern.RawText == "cluster-admin/guests/grant");

        var address = services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(60) };
        var problems = new List<string>();
        var detailAnswered = false;
        foreach (var (method, pattern) in routes)
        {
            var raw = pattern.RawText!;
            var path = Path(pattern, name =>
                name.Contains("cluster", StringComparison.OrdinalIgnoreCase) ? Cluster
                : name.Contains("section", StringComparison.OrdinalIgnoreCase) ? "circularity"
                : name.Contains("version", StringComparison.OrdinalIgnoreCase) ? "1"
                : version.DigitalProductPassportId);
            var query = $"?id={Uri.EscapeDataString(batteryId)}&packId={Uri.EscapeDataString(pack.Id)}&q={Uri.EscapeDataString(serial)}";
            var guest = await CallAsync(http, database, method, path + query, Guest, pack.Id, batteryId);
            if (guest.Changed)
            {
                var visitor = await CallAsync(http, database, method, path + query, null, pack.Id, batteryId);
                if (!visitor.Changed && raw is not ("login" or "login/forgot-password"))
                {
                    problems.Add($"{method} /{raw}: the guest changed the database, status {(int)guest.Status}");
                }
            }

            var managed = raw.StartsWith("admin", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("cluster-admin", StringComparison.OrdinalIgnoreCase)
                || raw.StartsWith("api/", StringComparison.OrdinalIgnoreCase);
            if (managed && (int)guest.Status is >= 200 and < 300
                && (int)(await CallAsync(http, database, method, path + query, null, pack.Id, batteryId)).Status is not (>= 200 and < 300))
            {
                problems.Add($"{method} /{raw}: the guest was answered {(int)guest.Status}, a visitor isn't");
            }

            if (method == "GET" && raw == "dpp/{id}/detail")
            {
                detailAnswered = guest.Status == HttpStatusCode.OK;
            }
        }

        foreach (var problem in problems)
        {
            output.WriteLine(problem);
        }

        // The control: the same requests reach the admin pages for the customer's own admin, so a quiet sweep means something.
        await clusters.UpsertUserAsync("admin.sweep@example.test", "Admin", [AccessControlService.RoleNormalUser], BCrypt.Net.BCrypt.HashPassword(Password, 4));
        await clusters.UpsertClusterMembershipAsync("admin.sweep@example.test", Cluster, AccessControlService.RoleClusterAdmin);
        Assert.Equal(HttpStatusCode.OK, (await CallAsync(http, database, "GET", "/cluster-admin/users", "admin.sweep@example.test", pack.Id, batteryId)).Status);
        Assert.NotEqual(HttpStatusCode.OK, (await CallAsync(http, database, "GET", "/cluster-admin/users", Guest, pack.Id, batteryId)).Status);
        Assert.True(detailAnswered, "the named battery's detail page didn't answer the guest");
        Assert.True(problems.Count == 0, $"{problems.Count} problems:\n" + string.Join("\n", problems.Take(40)));
    }

    /// <summary>The padlock on a restricted tab of the detail page (_PassportTabs): there only for restricted data.</summary>
    private const string Padlock = "M5.5 7V5.5a2.5 2.5 0 0 1 5 0V7";

    [Fact]
    public async Task AnotherBatteryOfTheSameCustomer_ShouldGiveTheGuestOnlyWhatAVisitorGets()
    {
        // Review, test gap: the same customer's battery the grant doesn't name, over HTTP: detail page (with its live
        // values), accident reports page and an accident report's file. The named battery is the control.
        var context = mongo.NewContext();
        var store = new DppStore(context);
        await store.EnsureIndexesAsync();
        var seed = DppTestSeed.Load();
        await store.InsertAsync(new BatteryFamily { Id = seed.Sources.Model.FamilyId, Name = "Test battery family" });
        await store.InsertAsync(seed.Sources.Model);
        await store.InsertAsync(seed.Sources.Site);
        await store.InsertAsync(seed.Sources.Batch);
        await store.InsertAsync(seed.Sources.Operator);
        await store.InsertAsync(seed.Sources.Version!);
        await store.InsertAsync(seed.Sources.Pack);
        var second = DppTestSeed.Load().Sources.Pack;
        var other = new BatteryPack { Id = "pack-not-named", BatchId = second.BatchId, OperatorId = second.OperatorId, Values = second.Values, SoftwareVersionId = second.SoftwareVersionId };
        other.Values["batterySerialNumber"] = new BatteryPassWeb.Dpp.Values.AttributeValue { Value = System.Text.Json.Nodes.JsonValue.Create("VPC8C05-6791"), GeneratedAtUtc = DateTime.UtcNow, Source = "team" };
        other.Values["uniqueProductIdentifier"] = new BatteryPassWeb.Dpp.Values.AttributeValue { Value = System.Text.Json.Nodes.JsonValue.Create("urn:test:battery-not-named"), GeneratedAtUtc = DateTime.UtcNow, Source = "team" };
        await store.InsertAsync(other);
        await using var app = Build(context);
        await app.StartAsync();
        var services = app.Services;
        var database = context.Database!;

        var clusters = services.GetRequiredService<ClusterRepository>();
        await clusters.UpsertClusterAsync(Cluster, "Real customer");
        await clusters.AuthoriseAsync(Cluster);
        var named = seed.Sources.Pack;
        var documents = services.GetRequiredService<BatteryPassWeb.Dpp.Documents.DocumentService>();
        var reports = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pack in new[] { named, other })
        {
            await store.SetPackClusterAsync(pack.Id, Cluster);
            Assert.Null((await services.GetRequiredService<PublicationService>().PublishAsync(PublicationTesting.Team, pack.Id)).Problem);
            var report = await documents.AddAccidentReportAsync(PublicationTesting.Team, pack.Id, new BatteryPassWeb.Dpp.Documents.DocumentUpload("incident.pdf", DocumentTesting.Pdf($"incident {pack.Id}")));
            reports[pack.Id] = Assert.IsType<string>(report.Document?.Id);
        }

        await clusters.UpsertUserAsync(Guest, "Guest", [AccessControlService.RoleNormalUser], BCrypt.Net.BCrypt.HashPassword(Password, 4));
        Assert.True(await services.GetRequiredService<GuestGrants>().AddAsync(new GuestGrant
        {
            ClusterId = Cluster,
            Email = Guest,
            PackIds = [named.Id],
            EndDate = GuestAccess.Today(DateTimeOffset.UtcNow).AddDays(30).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            GrantedBy = "team@example.test",
        }, "team@example.test"));

        var address = services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(60) };
        async Task<Answer> Get(string url, string? email) => await CallAsync(http, database, "GET", url, email, named.Id, "unused");
        async Task<string> DetailOf(BatteryPack pack) => "/dpp/" + Uri.EscapeDataString((await store.GetActiveVersionAsync(pack.Id))!.DigitalProductPassportId) + "/detail";

        // The control: on the named battery the guest gets restricted tabs, the accident reports and their file.
        var namedDetail = await Get(await DetailOf(named), Guest);
        Assert.Equal(HttpStatusCode.OK, namedDetail.Status);
        Assert.Contains(Padlock, namedDetail.Body, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await Get($"/dpp/packs/{named.Id}/accidents", Guest)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Get($"/dpp/documents/{reports[named.Id]}", Guest)).Status);

        // The other battery: the public page only, as a visitor gets it; no live values, no accident reports, no file.
        var otherDetail = await Get(await DetailOf(other), Guest);
        Assert.Equal(HttpStatusCode.OK, otherDetail.Status);
        Assert.DoesNotContain(Padlock, otherDetail.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"tab-live\"", otherDetail.Body, StringComparison.Ordinal);
        Assert.NotEqual(HttpStatusCode.OK, (await Get($"/dpp/packs/{other.Id}/accidents", Guest)).Status);
        var file = await Get($"/dpp/documents/{reports[other.Id]}", Guest);
        Assert.NotEqual(HttpStatusCode.OK, file.Status);
        Assert.DoesNotContain("incident pack-not-named", file.Body, StringComparison.Ordinal);
    }

    private sealed record Answer(HttpStatusCode Status, string Body, bool Changed);

    private static async Task<Answer> CallAsync(HttpClient http, IMongoDatabase database, string method, string url, string? email, string packId, string batteryId)
    {
        var writes = method != "GET" && method != "HEAD";
        var before = writes ? await SnapshotAsync(database) : null;
        using var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (email is not null)
        {
            request.Headers.Add(Header, email);
        }

        if (writes)
        {
            request.Content = url.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)
                ? new StringContent($"{{\"batteryId\":\"{batteryId}\",\"clusterId\":\"{Cluster}\"}}", Encoding.UTF8, "application/json")
                : new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["id"] = batteryId, ["packId"] = packId, ["batteryId"] = batteryId, ["reason"] = "Guest reason", ["note"] = "Guest note",
                    ["clusterId"] = Cluster, ["toClusterId"] = Cluster, ["accept"] = "true", ["confirm"] = "true", ["what"] = "repaired",
                    ["name"] = "Guest", ["email"] = "guest.new@example.test", ["role"] = "member", ["password"] = Password,
                    ["passwordConfirmation"] = Password, ["systemRole"] = "member", ["text"] = "Guest text", ["confirmId"] = batteryId,
                    ["endDate"] = DateTime.UtcNow.AddDays(10).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                });
        }

        using var response = await http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return new Answer(response.StatusCode, text, writes && await SnapshotAsync(database) != before);
    }

    /// <summary>A fingerprint of everything stored but the logs.</summary>
    private static async Task<string> SnapshotAsync(IMongoDatabase database)
    {
        var text = new StringBuilder();
        foreach (var name in (await (await database.ListCollectionNamesAsync()).ToListAsync()).Order(StringComparer.Ordinal))
        {
            if (name.Contains("audit", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var record in await database.GetCollection<BsonDocument>(name).Find(FilterDefinition<BsonDocument>.Empty).ToListAsync())
            {
                text.Append(name).Append(record.ToJson());
            }
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static string Path(RoutePattern pattern, Func<string, string> value)
    {
        var path = new StringBuilder();
        foreach (var segment in pattern.PathSegments)
        {
            path.Append('/');
            foreach (var part in segment.Parts)
            {
                path.Append(part switch
                {
                    RoutePatternLiteralPart literal => literal.Content,
                    RoutePatternParameterPart parameter => Uri.EscapeDataString(value(parameter.Name)),
                    RoutePatternSeparatorPart separator => separator.Content,
                    _ => string.Empty,
                });
            }
        }

        return path.Length == 0 ? "/" : path.ToString();
    }

    /// <summary>The app's controllers and services on the test database, with a header sign-in and no antiforgery check (as the demo sweep).</summary>
    private static WebApplication Build(MongoContext context)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(DppController).Assembly.GetName().Name,
            ContentRootPath = System.IO.Path.GetDirectoryName(DppTestFiles.RepoFile("web", "Program.cs")),
            EnvironmentName = Environments.Development,
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration["DPP_PASSPORT_CHECK"] = "off";
        builder.Logging.ClearProviders();
        var options = new BatteryPassOptions { AppBaseUrl = DocumentTesting.BaseUrl, DemoAdminEmail = string.Empty, ExternalApiEncryptionKey = "guest-test-key-for-the-token-hashes-0000" };
        var services = builder.Services;
        services.AddSingleton(Options.Create(options));
        services.AddSingleton(context);
        services.AddSingleton(DemoDataSwitch.On);
        services.AddSingleton(SigningTesting.Keys);
        services.AddSingleton<ClusterRepository>();
        services.AddSingleton<ApplicationAuditService>();
        services.AddSingleton<ApplicationSettingsService>();
        services.AddSingleton<AuthenticationSessionService>();
        services.AddSingleton<AccessControlService>();
        services.AddSingleton<PassportQrCodeService>();
        services.AddSingleton<IEmailSender, NoMail>();
        services.AddSingleton<AuthService>();
        services.AddSingleton(new ExternalApiSecurityService(options.ExternalApiEncryptionKey));
        services.AddSingleton<ExternalApiRepository>();
        services.AddDpp();
        services.AddSingleton<DemoDataService>();
        services.AddControllersWithViews().AddApplicationPart(typeof(DppController).Assembly);
        services.Replace(ServiceDescriptor.Singleton<IAntiforgery, NoAntiforgery>());
        services.AddAuthentication(GuestAuthentication.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, GuestAuthentication>(GuestAuthentication.SchemeName, _ => { })
            .AddCookie();
        services.AddAuthorization(authorization =>
        {
            authorization.AddPolicy("AdminOnly", policy => policy.RequireRole("admin"));
            authorization.AddPolicy("ClusterAdminOrAdmin", policy => policy.RequireRole("clusterAdmin", "admin"));
        });
        services.AddRateLimiter(_ => { });

        var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        return app;
    }

    /// <summary>Signs in the account the request names, as the app's sign-in would make it.</summary>
    private sealed class GuestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, AuthService auth)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "Guest";

        protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var email = Request.Headers[Header].ToString();
            if (email.Length == 0)
            {
                return AuthenticateResult.NoResult();
            }

            var principal = await auth.CreatePrincipalForUserAsync(email);
            return principal is null
                ? AuthenticateResult.Fail("no such account")
                : AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(principal.Claims, SchemeName)), SchemeName));
        }
    }

    private sealed class NoAntiforgery : IAntiforgery
    {
        private static readonly AntiforgeryTokenSet Tokens = new("guest", "guest", "__RequestVerificationToken", "RequestVerificationToken");

        public AntiforgeryTokenSet GetAndStoreTokens(HttpContext httpContext) => Tokens;

        public AntiforgeryTokenSet GetTokens(HttpContext httpContext) => Tokens;

        public Task<bool> IsRequestValidAsync(HttpContext httpContext) => Task.FromResult(true);

        public Task ValidateRequestAsync(HttpContext httpContext) => Task.CompletedTask;

        public void SetCookieTokenAndHeader(HttpContext httpContext)
        {
        }
    }

    private sealed class NoMail : IEmailSender
    {
        public bool IsConfigured => false;

        public Task SendTemporaryPasswordAsync(string recipientEmail, string temporaryPassword, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
