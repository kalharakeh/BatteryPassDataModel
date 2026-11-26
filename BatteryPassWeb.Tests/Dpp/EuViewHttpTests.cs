using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.EuView;
using static BatteryPassWeb.Tests.Dpp.RegistryTokenTesting;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Item 3 of package R2: the EU view at the battery's address, over real HTTP requests (R3's test site). The address
/// the battery's QR code and the registry resolve, asked for data, answers the EU public view; with the EU registry's
/// token, the four views in one object. The ".json" addresses and the API keep the BatteryPass-Ready format. The detached
/// proof is served beside the EU public view. A bad token is still 401, never the public part.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class EuViewHttpTests(MongoFixture mongo) : IDisposable
{
    private const string Browser = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";
    private static readonly EuSchemas Schemas = EuSchemas.Load();
    private readonly ECDsa _key = NewKey();

    public void Dispose() => _key.Dispose();

    private string ValidToken() => Token(_key, Header(), Claims(DateTimeOffset.UtcNow.AddSeconds(-2)));

    private static async Task<JsonObject> JsonAsync(HttpResponseMessage answer)
    {
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("application/json", answer.Content.Headers.ContentType?.MediaType);
        return JsonNode.Parse(await answer.Content.ReadAsStringAsync())!.AsObject();
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData("application/ld+json")]
    [InlineData("*/*")]
    [InlineData("")]
    public async Task TheBatterysAddress_AskedForData_ShouldAnswerTheEuPublicView(string accept)
    {
        await using var site = await RegistryTokenHttpTests.StartAsync(mongo, _key, dunsIds: true);
        var (summary, version) = await site.DemoBatteryAsync();

        foreach (var path in new[] { summary, $"{summary}/v{version}" })
        {
            using var answer = await site.GetAsync(path, accept);
            var data = await JsonAsync(answer);

            Assert.Empty(Schemas.Check(EuViewName.Pub, data));
            Assert.Empty(Schemas.Undeclared(EuViewName.Pub, data));
            Assert.Null(data["batteryPassportData"]);
            Assert.Null(data["proof"]);
            Assert.Null(data["batteryStatus"]); // nothing restricted without the token
            Assert.Equal(["Accept", "Authorization"], answer.Headers.Vary);
            Assert.True(answer.Headers.CacheControl is { NoCache: true, NoStore: true, Private: false });
            Assert.Contains(answer.Headers.GetValues("Link"), link => link.Contains($"{path}.eu-proof.json", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task TheJsonAddresses_ShouldKeepTheBatteryPassReadyFormat_WithItsProof()
    {
        await using var site = await RegistryTokenHttpTests.StartAsync(mongo, _key, dunsIds: true);
        var (summary, version) = await site.DemoBatteryAsync();

        foreach (var path in new[] { $"{summary}.json", $"{summary}/v{version}.json" })
        {
            using var answer = await site.GetAsync(path, "application/json");
            var data = await JsonAsync(answer);

            Assert.NotNull(data["dppHeader"]);
            Assert.NotNull(data["batteryPassportData"]);
            Assert.NotNull(data["proof"]);
            Assert.Null(data["contentSpecificationIds"]);
        }
    }

    [Theory]
    [InlineData("", "application/json")]
    [InlineData("", Browser)]
    [InlineData("/v{0}", "application/json")]
    public async Task AValidToken_ShouldGetTheFourEuViewsInOneObject(string suffix, string accept)
    {
        await using var site = await RegistryTokenHttpTests.StartAsync(mongo, _key, dunsIds: true);
        var (summary, version) = await site.DemoBatteryAsync();

        using var answer = await site.GetAsync(summary + string.Format(System.Globalization.CultureInfo.InvariantCulture, suffix, version), accept, $"Bearer {ValidToken()}");
        var data = await JsonAsync(answer);

        Assert.True(answer.Headers.CacheControl is { Private: true, NoStore: true, Public: false });
        Assert.Empty(Schemas.CheckAll(data));
        Assert.Empty(Schemas.UndeclaredInAny(data));
        Assert.NotNull(data["detailedComposition"]);
        Assert.NotNull(data["complianceTestReportResults"]);
        Assert.NotNull(data["batteryStatus"]);
        Assert.Null(data["batteryPassportData"]);
        Assert.Null(data["proof"]);
    }

    /// <summary>
    /// Round two, M1 (decision 98): the ".json" addresses answer the app's own format for every caller, a valid registry
    /// token included, exactly as v3.9 did: the passport cut for the reader "EU registry", in BatteryPass-Ready's shape.
    /// </summary>
    [Fact]
    public async Task AValidToken_AtTheJsonAddresses_ShouldGetTheBatteryPassReadyPassport_AsInV39()
    {
        await using var site = await RegistryTokenHttpTests.StartAsync(mongo, _key, dunsIds: true);
        var (summary, version) = await site.DemoBatteryAsync();
        var api = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<BatteryPassWeb.Dpp.Api.PassportApi>(site.Services);
        var expected = (await api.ReadAsync(BatteryPassWeb.Dpp.Access.DppReaders.EuRegistry(Organisation), Uri.UnescapeDataString(summary["/dpp/".Length..])))!.Passport;

        foreach (var path in new[] { $"{summary}.json", $"{summary}/v{version}.json" })
        {
            using var answer = await site.GetAsync(path, "application/json", $"Bearer {ValidToken()}");
            var data = await JsonAsync(answer);

            Assert.True(answer.Headers.CacheControl is { Private: true, NoStore: true, Public: false }, path);
            Assert.Equal(expected.ToJsonString(), data.ToJsonString()); // v3.9's answer: the passport as the reader "EU registry" sees it
            Assert.Null(data["contentSpecificationIds"]);
        }
    }

    [Fact]
    public async Task ABadToken_ShouldStillBe401_NeverThePublicView()
    {
        await using var site = await RegistryTokenHttpTests.StartAsync(mongo, _key, dunsIds: true);
        var (summary, _) = await site.DemoBatteryAsync();

        using var answer = await site.GetAsync(summary, "application/json", $"Bearer {Guid.NewGuid():N}");

        Assert.Equal(HttpStatusCode.Unauthorized, answer.StatusCode);
        var text = await answer.Content.ReadAsStringAsync();
        Assert.DoesNotContain("contentSpecificationIds", text, StringComparison.Ordinal);
        Assert.DoesNotContain("batteryPassportData", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheDetachedProof_ShouldVerifyTheEuPublicViewServed()
    {
        await using var site = await RegistryTokenHttpTests.StartAsync(mongo, _key, dunsIds: true);
        var (summary, version) = await site.DemoBatteryAsync();

        foreach (var path in new[] { summary, $"{summary}/v{version}" })
        {
            using var view = await site.GetAsync(path, "application/json");
            using var proofAnswer = await site.GetAsync($"{path}.eu-proof.json", Browser);
            var data = await JsonAsync(view);
            var proof = await JsonAsync(proofAnswer);

            Assert.Equal("DataIntegrityProof", proof["type"]!.GetValue<string>());
            Assert.Equal(BatteryPassWeb.Dpp.Signing.CanonicalJson.Hash(EuProof.SignedPart(data)), proof["hash"]!.GetValue<string>());
            var signature = new BatteryPassWeb.Dpp.Signing.SignatureProof
            {
                Type = proof["type"]!.GetValue<string>(),
                Cryptosuite = proof["cryptosuite"]!.GetValue<string>(),
                CreatedUtc = DateTime.UtcNow,
                Issuer = proof["issuer"]!.GetValue<string>(),
                VerificationMethod = proof["verificationMethod"]!.GetValue<string>(),
                Hash = proof["hash"]!.GetValue<string>(),
                ProofValue = proof["proofValue"]!.GetValue<string>(),
                PublicKeyX = proof["publicKeyX"]!.GetValue<string>(),
                PublicKeyY = proof["publicKeyY"]!.GetValue<string>(),
            };
            Assert.True(BatteryPassWeb.Dpp.Signing.PassportSigner.Verify(EuProof.SignedPart(data), signature));
            Assert.True(proofAnswer.Headers.CacheControl is { NoCache: true, NoStore: true });
        }
    }

    /// <summary>R2 round two, L2: the link to the proof is built from the passport's ID, so a closing slash doesn't break it.</summary>
    [Fact]
    public async Task TheLinkToTheProof_ShouldBeRight_WithAClosingSlash()
    {
        await using var site = await RegistryTokenHttpTests.StartAsync(mongo, _key, dunsIds: true);
        var (summary, _) = await site.DemoBatteryAsync();

        using var answer = await site.GetAsync($"{summary}/", "application/json");

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal($"<{summary}.eu-proof.json>; rel=\"describedby\"; type=\"application/json\"", Assert.Single(answer.Headers.GetValues("Link")));
    }

    /// <summary>R2 round two, L2 and M2: a version without a proof (published before its EU views were stored) has no link to one.</summary>
    [Fact]
    public async Task AVersionWithoutAProof_ShouldHaveNoLinkToOne()
    {
        await using var site = await RegistryTokenHttpTests.StartAsync(mongo, _key, dunsIds: true);
        var (summary, version) = await site.DemoBatteryAsync();
        await site.Rig.Context.Database!.GetCollection<MongoDB.Bson.BsonDocument>(BatteryPassWeb.Dpp.Store.DppStore.Versions).UpdateManyAsync(
            MongoDB.Driver.Builders<MongoDB.Bson.BsonDocument>.Filter.Empty,
            MongoDB.Driver.Builders<MongoDB.Bson.BsonDocument>.Update.Unset("EuViews"));

        foreach (var path in new[] { summary, $"{summary}/v{version}" })
        {
            using var answer = await site.GetAsync(path, "application/json");
            using var proof = await site.GetAsync($"{path}.eu-proof.json", "application/json");
            var data = await JsonAsync(answer);

            Assert.Empty(Schemas.Check(EuViewName.Pub, data)); // built on read, still the EU view
            Assert.False(answer.Headers.Contains("Link"), path);
            Assert.Equal(HttpStatusCode.NotFound, proof.StatusCode);
        }
    }

    /// <summary>R2 round two, L1: the proof's address follows R3's rule: a request with a credential is never anonymous.</summary>
    [Fact]
    public async Task TheProofsAddress_ShouldRefuseABadCredential_AsTheDataAddressesDo()
    {
        await using var site = await RegistryTokenHttpTests.StartAsync(mongo, _key, dunsIds: true);
        var (summary, _) = await site.DemoBatteryAsync();
        var path = $"{summary}.eu-proof.json";

        using var junk = await site.GetAsync(path, "application/json", $"Bearer {Guid.NewGuid():N}");
        using var basic = await site.GetAsync(path, "application/json", "Basic dXNlcjpwYXNz");
        using var query = await site.GetAsync($"{path}?access_token={ValidToken()}", "application/json");
        using var valid = await site.GetAsync(path, "application/json", $"Bearer {ValidToken()}");
        using var anonymous = await site.GetAsync(path, "application/json");

        Assert.Equal(HttpStatusCode.Unauthorized, junk.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, basic.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, query.StatusCode);
        Assert.DoesNotContain("proofValue", await junk.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal((await anonymous.Content.ReadAsStringAsync()), await valid.Content.ReadAsStringAsync()); // the proof is public
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
    }

    [Fact]
    public async Task AnUnknownBattery_ShouldHaveNoEuViewAndNoProof()
    {
        await using var site = await RegistryTokenHttpTests.StartAsync(mongo, _key, dunsIds: true);

        using var view = await site.GetAsync("/dpp/UN778474481-NO-SUCH-0000", "application/json");
        using var proof = await site.GetAsync("/dpp/UN778474481-NO-SUCH-0000.eu-proof.json", "application/json");

        Assert.Equal(HttpStatusCode.NotFound, view.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, proof.StatusCode);
        Assert.Equal("application/json", proof.Content.Headers.ContentType?.MediaType);
    }
}
