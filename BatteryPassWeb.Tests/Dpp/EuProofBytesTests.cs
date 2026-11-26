using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Access;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// R2 round two, L8: an outside checker can rebuild the bytes the EU proof signs from the served EU public view and the
/// published rules alone. The rules (the app's canonical form, not JCS, RFC 8785): object keys sorted by ordinal, no
/// whitespace, a whole number written as an integer, any other number in its shortest round-trip form (0.0008, 5E-07),
/// strings escaped only where JSON requires it (UTF-8 kept), the text as UTF-8; the hash is "sha256:" and its lowercase
/// hex; the signature ECDSA P-256 over those bytes (IEEE P1363, base64url). Nothing here calls the app's CanonicalJson.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class EuProofBytesTests(MongoFixture mongo)
{
    /// <summary>
    /// The seed's EU public view without dppStatus and lastUpdate, written by the rules above; the version's passport ID
    /// (#5), which is new for every publication, stands as {passportId}.
    /// </summary>
    internal const string SeedSignedPart = SeedSignedPartText.Value;

    [Fact]
    public async Task TheSignedBytes_ShouldBeRebuiltFromTheServedView_ByTheRulesAlone()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var page = (await PassportPagesTests.Pages(rig).SummaryAsync(Reader.Anonymous, PassportPagesTests.Identifier(rig)))!;
        var served = JsonNode.Parse(page.EuPublicData!.ToJsonString())!.AsObject(); // as a reader receives it
        var proof = page.EuPublicProof!;

        served.Remove("dppStatus");
        served.Remove("lastUpdate");
        var text = Canonical(served);

        Assert.Equal(SeedSignedPart.Replace("{passportId}", served["digitalProductPassportId"]!.GetValue<string>(), StringComparison.Ordinal), text);
        var bytes = Encoding.UTF8.GetBytes(text);
        Assert.Equal("sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes)), proof.Hash);
        using var key = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = FromBase64Url(proof.PublicKeyX), Y = FromBase64Url(proof.PublicKeyY) },
        });
        Assert.True(key.VerifyData(bytes, FromBase64Url(proof.ProofValue), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
    }

    /// <summary>The rules on a small document, written out by hand.</summary>
    [Fact]
    public void TheRules_ShouldGiveThisText()
    {
        var document = JsonNode.Parse("""{ "b": [2, 1.5, 0.0008, 0.0000005, 520.0, -20], "a": "Exempelvägen \"1\"", "c": { "y": true, "x": null } }""");

        Assert.Equal("""{"a":"Exempelvägen \"1\"","b":[2,1.5,0.0008,5E-07,520,-20],"c":{"x":null,"y":true}}""", Canonical(document));
        Assert.Equal(Canonical(document), BatteryPassWeb.Dpp.Signing.CanonicalJson.Serialize(document)); // the app writes the same
    }

    /// <summary>The rules, written for this test from their description only.</summary>
    private static string Canonical(JsonNode? node) => node switch
    {
        null => "null",
        JsonObject parent => "{" + string.Join(",", parent.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => Quote(pair.Key) + ":" + Canonical(pair.Value))) + "}",
        JsonArray items => "[" + string.Join(",", items.Select(Canonical)) + "]",
        JsonValue value when value.GetValueKind() == System.Text.Json.JsonValueKind.String => Quote(value.GetValue<string>()),
        JsonValue value when value.GetValueKind() == System.Text.Json.JsonValueKind.Number => Number(double.Parse(value.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture)),
        _ => node.ToJsonString(), // true, false
    };

    private static string Number(double number) =>
        number == Math.Floor(number) && Math.Abs(number) < 1e15
            ? ((long)number).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : number.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    private static string Quote(string text)
    {
        var quoted = new StringBuilder("\"");
        foreach (var c in text)
        {
            quoted.Append(c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                '\b' => "\\b",
                '\f' => "\\f",
                < ' ' => $"\\u{(int)c:X4}",
                _ => c.ToString(),
            });
        }

        return quoted.Append('"').ToString();
    }

    private static byte[] FromBase64Url(string text) =>
        Convert.FromBase64String(text.Replace('-', '+').Replace('_', '/') + new string('=', (4 - (text.Length % 4)) % 4));
}

/// <summary>The fixed expected text (kept apart so the test reads short).</summary>
internal static class SeedSignedPartText
{
    public const string Value = """{"batteryCapacity":{"unit":"https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#ampereHour","value":200},"batteryCategory":"https://repository.product-passport.ec.europa.eu/product/batteries/vocabs/battery-category#industrialBattery","batteryChemistry":["https://repository.product-passport.ec.europa.eu/product/batteries/vocabs/battery-chemistry#lithiumIonNMC"],"batteryIdentification":{"batchNumber":"EXB-SWE-2026","modelIdentifier":"EXB-NMC-100","serialNumber":"VPC8C05-6788"},"batteryWeight":{"unit":"https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#kilogram","value":512.5},"chemicalSymbol":["https://repository.product-passport.ec.europa.eu/product/batteries/vocabs/battery-chemical-symbol#cadmiumSymbol","https://repository.product-passport.ec.europa.eu/product/batteries/vocabs/battery-chemical-symbol#leadSymbol"],"commercialWarrantyPeriod":96,"contentSpecificationIds":["https://repository.product-passport.ec.europa.eu/core/1.0.0","https://repository.product-passport.ec.europa.eu/product/batteries/1.0.0","https://repository.product-passport.ec.europa.eu/product/batteries/subgroup/ind/1.0.0"],"criticalRawMaterials":["https://repository.product-passport.ec.europa.eu/core/vocabs/critical-raw-material#cobalt","https://repository.product-passport.ec.europa.eu/core/vocabs/critical-raw-material#lithium","https://repository.product-passport.ec.europa.eu/core/vocabs/critical-raw-material#graphite","https://repository.product-passport.ec.europa.eu/core/vocabs/critical-raw-material#nickelBatteryGrade"],"cycleLifeChargeCRate":{"unit":"https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#reciprocalHour","value":0.5},"cycleLifeReferenceTest":{"en-GB":"IEC 62660-1"},"digitalProductPassportId":"{passportId}","euDeclarationOfConformity":{"contentType":"application/pdf","language":"en-GB","resourceTitle":"EU declaration of conformity","url":"https://www.batteries.scania.test/battery/eu-declaration-of-conformity.pdf"},"expectedLifetimeCycles":4000,"extinguishingAgent":{"en-GB":"Water (fire class B)"},"granularity":"https://repository.product-passport.ec.europa.eu/core/vocabs/granularity-level#item","hazardousSubstances":["Lithium hexafluorophosphate"],"initialRoundTripEnergyEfficiency":{"unit":"https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#percent","value":95},"internalCellResistance":{"unit":"https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#ohm","value":1},"internalPackResistance":{"unit":"https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#ohm","value":1},"manufacturerContactDetails":{"manufacturerEmail":"mailto:battery.passport@batteries.scania.test","manufacturerWebsite":"https://www.batteries.scania.test"},"manufacturerIdentification":{"manufacturerName":"Example Battery Systems AB","manufacturerTradeName":"Example Batteries"},"manufacturerPostalAddress":"Exempelvägen 1, 111 11 Stockholm, Sweden","manufacturingDate":"2026-09","manufacturingPlace":{"manufacturingCity":"Stockholm","manufacturingCountry":"SWE","manufacturingRegion":"Stockholm County"},"maximumVoltage":{"unit":"https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#volt","value":740,"valueRange":{"lowerBound":-20,"observedCharacteristic":"https://repository.product-passport.ec.europa.eu/core/vocabs/observed-characteristic#temperature","unit":"https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#degreeCelsius","upperBound":45}},"minimalVoltage":{"unit":"https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#volt","value":520,"valueRange":{"lowerBound":-20,"observedCharacteristic":"https://repository.product-passport.ec.europa.eu/core/vocabs/observed-characteristic#temperature","unit":"https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#degreeCelsius","upperBound":45}},"nominalVoltage":{"unit":"https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#volt","value":650,"valueRange":{"lowerBound":-20,"observedCharacteristic":"https://repository.product-passport.ec.europa.eu/core/vocabs/observed-characteristic#temperature","unit":"https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#degreeCelsius","upperBound":45}},"notInUseTemperatureRange":{"notInUseTemperatureRangeTest":{"en-GB":"Storage test to IEC 62660-1 between -30 °C and 55 °C"},"valueRange":{"lowerBound":-30,"observedCharacteristic":"https://repository.product-passport.ec.europa.eu/core/vocabs/observed-characteristic#temperature","unit":"https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#degreeCelsius","upperBound":55}},"originalPowerCapability":{"unit":"https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#watt","value":250000},"powerLimit":[{"unit":"https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#watt","value":300000}],"registrantIdentity":"Example Battery Systems AB","renewableContentShare":{"unit":"https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#percent","value":3},"roundTripEfficiencyAtHalfCycleLife":{"unit":"https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#percent","value":92},"separateCollectionSymbol":true,"uniqueProductIdentifier":"urn:test:battery:VPC8C05-6788","wasteBatteryPreventionManagementInfo":{"batteryLabelSymbolMeaning":{"en-GB":"The crossed-out wheeled bin means the battery must be collected separately from other waste."},"batterySubstancesImpact":{"en-GB":"Thrown away with other waste, the electrolyte and metals can harm soil, water and health."},"endUserRoleInSeparateCollection":{"en-GB":"Never put the battery with other waste: hand it in for separate collection at its end of life."},"endUserRoleInWastePrevention":{"en-GB":"Use and store the battery as the manual says, and have it repaired rather than replaced."},"preparationForRepurposingFacilities":{"en-GB":"Authorised repurposing facility: Example Second-Life Hub, Sweden."},"preparationForReuseFacilities":{"en-GB":"Authorised re-use facility: Example Re-use Centre, Sweden."},"separateCollectionPoints":{"en-GB":"Collection points for industrial batteries: https://www.batteries.scania.test/battery/collection-points"},"takeBackCollectionPoints":{"en-GB":"The manufacturer takes the battery back free of charge: contact your Scania dealer."},"wasteBatterySafetyInstructions":{"en-GB":"Store a damaged battery dry and ventilated, away from anything that burns, and call the dealer."},"wasteBatteryTreatmentFacilities":{"en-GB":"Authorised recycling plant: Example Recycling AB, Sweden."}}}""";
}
