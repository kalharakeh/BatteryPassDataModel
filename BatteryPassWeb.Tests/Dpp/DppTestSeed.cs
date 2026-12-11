using System.Globalization;
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// One fully filled test pack (seed-other-industrial.json): every stored attribute has a value in the schema's own
/// form, and the pack re-states #59 (capacity fade 4 % instead of the model's 0 %). Each call returns fresh records. The
/// model's Performance and durability values are its software version's (package SV1): the seed's file keeps them under
/// "model", and they are moved to the version 01.32.07, which the pack runs.
/// </summary>
internal static class DppTestSeed
{
    /// <summary>The seed model's answers to its three questions: yes to all (R01).</summary>
    public static readonly BatteryPassWeb.Dpp.Catalog.ModelAnswers Answers = new(true, true, true);

    public static readonly DateTime GeneratedAtUtc = new(2026, 10, 28, 9, 30, 0, DateTimeKind.Utc);

    /// <summary>The seed model's software version (package SV1).</summary>
    public const string VersionId = "version-test";

    public const string VersionNumber = "01.32.07";

    public static SeedPassport Load()
    {
        var root = JsonNode.Parse(File.ReadAllText(DppTestFiles.RepoFile("BatteryPassWeb.Tests", "Dpp", "seed-other-industrial.json")))!;
        var header = root["header"]!;
        var model = root["model"]!;
        var site = root["site"]!;
        var batch = root["batch"]!;
        var economicOperator = root["operator"]!;
        var pack = root["pack"]!;
        var modelValues = Values(model);
        var versionValues = modelValues.Where(pair => IsVersionValue(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        foreach (var key in versionValues.Keys)
        {
            modelValues.Remove(key);
        }

        var sources = new PassportSources(
            new BatteryPack
            {
                Id = Text(pack, "id"),
                BatchId = Text(pack, "batchId"),
                OperatorId = Text(pack, "operatorId"),
                ClusterId = Text(pack, "clusterId"),
                Values = Values(pack),
                SoftwareVersionId = VersionId,
            },
            new ProductionBatch
            {
                Id = Text(batch, "id"),
                ModelId = Text(batch, "modelId"),
                SiteId = Text(batch, "siteId"),
                Year = batch["year"]!.GetValue<int>(),
                Values = Values(batch),
            },
            new BatteryModel
            {
                Id = Text(model, "id"),
                FamilyId = Text(model, "familyId"),
                Name = Text(model, "name"),
                Values = modelValues,

                // The seed fills every conditional value, so its model answers yes to its three questions (R01).
                HasCommercialWarranty = true,
                MadeForCyclingUse = true,
                CadmiumOrLeadAboveLimit = true,
            },
            new ManufacturingSite { Id = Text(site, "id"), Name = Text(site, "name"), Values = Values(site) },
            new EconomicOperator { Id = Text(economicOperator, "id"), Name = Text(economicOperator, "name"), Values = Values(economicOperator) },
            new SoftwareVersion { Id = VersionId, ModelId = Text(model, "id"), Number = VersionNumber, Values = versionValues, CreatedAtUtc = GeneratedAtUtc });

        var passportHeader = new PassportHeader(
            Text(header, "digitalProductPassportId"),
            Text(header, "dppStatus"),
            DateTime.Parse(Text(header, "lastUpdatedUtc"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal));

        return new SeedPassport(sources, passportHeader);
    }

    private static string Text(JsonNode node, string name) => node[name]!.GetValue<string>();

    private static bool IsVersionValue(string property) =>
        BatteryPassWeb.Dpp.Catalog.AttributeCatalog.FindByProperty(property) is { } attribute && SourceValues.IsVersionValue(attribute);

    private static Dictionary<string, AttributeValue> Values(JsonNode record) =>
        record["values"]!.AsObject().ToDictionary(
            entry => entry.Key,
            entry => new AttributeValue { Value = entry.Value!.DeepClone(), GeneratedAtUtc = GeneratedAtUtc, Source = "seed" },
            StringComparer.Ordinal);
}

internal sealed record SeedPassport(PassportSources Sources, PassportHeader Header);
