// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;

namespace BatteryPassWeb.Dpp.Schemas;

/// <summary>One problem found by a schema check: where it is (a JSON pointer into the checked value) and what is wrong.</summary>
public sealed record SchemaIssue(string Location, string Message);

/// <summary>
/// The official BatteryPass-Ready v2.0.1 schemas for Other industrial batteries above 2 kWh, embedded in this
/// assembly (see Dpp/Schemas/v2.0.1/NOTICE.md). Checks whole passports, or single values against one property.
/// </summary>
public sealed class OfficialSchemas
{
    // Kassem Al-Harakeh, Battery Pass, 2026.
    public const string FullResourceName = "Dpp.Schemas.Other_Industrial_Above_2kWh_2.0.1.json";
    public const string Feb2027ResourceName = "Dpp.Schemas.Other_Industrial_Above_2kWh_Feb27_2.0.1.json";

    private const string BaseAddress = "https://battery-pass.local/schemas/v2.0.1/";
    private const string FullAddress = BaseAddress + "other-industrial.json";
    private const string Feb2027Address = BaseAddress + "other-industrial-feb27.json";
    private const string DefsPrefix = "#/$defs/";

    private static readonly EvaluationOptions ListOutput = new() { OutputFormat = OutputFormat.List };

    private readonly BuildOptions _buildOptions = new() { SchemaRegistry = new SchemaRegistry() };
    private readonly ConcurrentDictionary<string, Lazy<JsonSchema>> _propertySchemas = new(StringComparer.Ordinal);

    private OfficialSchemas()
    {
        var fullText = ReadResource(FullResourceName);
        var feb2027Text = ReadResource(Feb2027ResourceName);
        FullDocument = JsonNode.Parse(fullText)!;
        Feb2027Document = JsonNode.Parse(feb2027Text)!;
        Full = JsonSchema.FromText(fullText, _buildOptions, new Uri(FullAddress));
        Feb2027 = JsonSchema.FromText(feb2027Text, _buildOptions, new Uri(Feb2027Address));
        _fullWithTimes = JsonSchema.FromText(WithTemperatureTimes(fullText), _buildOptions, new Uri(BaseAddress + "other-industrial-temperature-times.json"));
        _feb2027WithTimes = JsonSchema.FromText(WithTemperatureTimes(feb2027Text), _buildOptions, new Uri(BaseAddress + "other-industrial-feb27-temperature-times.json"));
    }

    /// <summary>The two schemas with #87 as the data model's four times (<see cref="WithTemperatureTimes"/>).</summary>
    private readonly JsonSchema _fullWithTimes;

    private readonly JsonSchema _feb2027WithTimes;

    /// <summary>
    /// The BatteryPass data model's #87 (its Performance part 1.2.0, <c>TemperatureConditionsEntity</c>): the four
    /// extreme-temperature times and when they were measured, all required.
    /// </summary>
    private const string TemperatureConditions = """
        {
          "type": "object",
          "properties": {
            "timeExtremeHighTemp": { "type": "number" },
            "timeExtremeLowTemp": { "type": "number" },
            "timeExtremeHighTempCharging": { "type": "number" },
            "timeExtremeLowTempCharging": { "type": "number" },
            "lastUpdate": { "type": "string", "pattern": "^-?([1-9][0-9]{3,}|0[0-9]{3})-(0[1-9]|1[0-2])-(0[1-9]|[12][0-9]|3[01])T(([01][0-9]|2[0-3]):[0-5][0-9]:[0-5][0-9](\\.[0-9]+)?|(24:00:00(\\.0+)?))(Z|(\\+|-)((0[0-9]|1[0-3]):[0-5][0-9]|14:00))?$" }
          },
          "required": ["timeExtremeHighTemp", "timeExtremeLowTemp", "timeExtremeHighTempCharging", "timeExtremeLowTempCharging", "lastUpdate"]
        }
        """;

    /// <summary>
    /// A schema of the file with #87 as the data model's four times (the owner's decision of 7 Dec 2026, package T87). A
    /// passport checks against it unless its #87 is a temperature typed before the decision, in the file's °C, which checks
    /// against the file as published. The file's own text (<see cref="FullDocument"/>, read by the forms) is left as it is.
    /// </summary>
    private static string WithTemperatureTimes(string text)
    {
        var document = JsonNode.Parse(text)!;
        var definitions = document["$defs"]!.AsObject();
        definitions["temperatureConditions"] = JsonNode.Parse(TemperatureConditions);
        var property = definitions["performanceAndDurability"]!["properties"]!["temperatureInformation"]!.AsObject();
        property["$ref"] = DefsPrefix + "temperatureConditions";
        return document.ToJsonString();
    }

    /// <summary>The full schema as JSON, for reading property definitions and required lists.</summary>
    public JsonNode FullDocument { get; }

    /// <summary>The Feb-2027 variant as JSON.</summary>
    public JsonNode Feb2027Document { get; }

    public JsonSchema Full { get; }

    public JsonSchema Feb2027 { get; }

    /// <summary>Loads and builds both schemas. Build once and reuse it: building takes a moment.</summary>
    public static OfficialSchemas Load() => new();

    /// <summary>The definition of a property in a section (or "dppHeader"), with references followed; null if the full schema has no such property.</summary>
    public JsonObject? FindProperty(string section, string property) => FindProperty(FullDocument, section, property);

    public static JsonObject? FindProperty(JsonNode document, string section, string property)
    {
        var node = document["$defs"]?[section]?["properties"]?[property];
        return node is null ? null : Resolve(document, node);
    }

    /// <summary>Follows local "#/$defs/..." references until the node is a definition. All references in these schemas are local.</summary>
    public static JsonObject Resolve(JsonNode document, JsonNode node)
    {
        var current = node.AsObject();
        while (current["$ref"]?.GetValue<string>() is { } reference)
        {
            if (!reference.StartsWith(DefsPrefix, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Unsupported schema reference '{reference}'.");
            }

            current = document["$defs"]![reference[DefsPrefix.Length..]]!.AsObject();
        }

        return current;
    }

    /// <summary>The "required" list of a section (or "dppHeader"); empty when the schema has no such section.</summary>
    public static IReadOnlyList<string> RequiredProperties(JsonNode document, string section) =>
        document["$defs"]?[section]?["required"]?.AsArray().Select(name => name!.GetValue<string>()).ToArray() ?? [];

    /// <summary>
    /// Checks a whole passport against the full schema, or against the Feb-2027 variant; with #87 as the data model's
    /// four times unless the passport's #87 is an old typed temperature (package T87).
    /// </summary>
    public IReadOnlyList<SchemaIssue> CheckPassport(JsonNode passport, bool feb2027Variant)
    {
        var oldTemperature = passport?["batteryPassportData"]?["performanceAndDurability"]?["temperatureInformation"] is JsonObject temperature
            && temperature.ContainsKey("celsiusValue");
        return Evaluate(
            (feb2027Variant, oldTemperature) switch
            {
                (true, true) => Feb2027,
                (false, true) => Full,
                (true, false) => _feb2027WithTimes,
                (false, false) => _fullWithTimes,
            },
            passport);
    }

    /// <summary>Checks one value against its property's definition in the full schema.</summary>
    public IReadOnlyList<SchemaIssue> CheckProperty(string section, string property, JsonNode? value)
    {
        if (FindProperty(section, property) is null)
        {
            throw new ArgumentException($"The schema has no property {section}.{property}.", nameof(property));
        }

        var pointer = $"/$defs/{section}/properties/{property}";
        var schema = _propertySchemas.GetOrAdd(pointer, key => new Lazy<JsonSchema>(() => JsonSchema.FromText(
            $$"""{"$schema":"https://json-schema.org/draft/2020-12/schema","$ref":"{{FullAddress}}#{{key}}"}""",
            _buildOptions,
            new Uri($"{BaseAddress}property/{section}/{property}.json")))).Value;
        return Evaluate(schema, value);
    }

    private static IReadOnlyList<SchemaIssue> Evaluate(JsonSchema schema, JsonNode? instance)
    {
        var results = schema.Evaluate(JsonSerializer.SerializeToElement(instance), ListOutput);
        if (results.IsValid)
        {
            return [];
        }

        var issues = new List<SchemaIssue>();
        foreach (var result in (results.Details ?? []).Prepend(results))
        {
            foreach (var (keyword, message) in result.Errors ?? [])
            {
                issues.Add(new SchemaIssue(result.InstanceLocation.ToString(), $"{keyword}: {message}"));
            }
        }

        return issues;
    }

    private static string ReadResource(string name)
    {
        using var stream = typeof(OfficialSchemas).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Embedded schema '{name}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
