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
            Assert.Contains(answer.Headers.GetValues("Link"), link => link.Contains($"{path}/eu-proof.json", StringComparison.Ordinal));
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
    [InlineData(".json", "application/json")]
    public async Task AValidToken_ShouldGetTheFourEuViewsInOneObject(string suffix, string accept)
    {
        await using var site = await RegistryTokenHttpTests.StartAsync(mongo, _key, dunsIds: true);
        var (summary, _) = await site.DemoBatteryAsync();

        using var answer = await site.GetAsync(summary + suffix, accept, $"Bearer {ValidToken()}");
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
            using var proofAnswer = await site.GetAsync($"{path}/eu-proof.json", Browser);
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

    [Fact]
    public async Task AnUnknownBattery_ShouldHaveNoEuViewAndNoProof()
    {
        await using var site = await RegistryTokenHttpTests.StartAsync(mongo, _key, dunsIds: true);

        using var view = await site.GetAsync("/dpp/UN778474481-NO-SUCH-0000", "application/json");
        using var proof = await site.GetAsync("/dpp/UN778474481-NO-SUCH-0000/eu-proof.json", "application/json");

        Assert.Equal(HttpStatusCode.NotFound, view.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, proof.StatusCode);
        Assert.Equal("application/json", proof.Content.Headers.ContentType?.MediaType);
    }
}
