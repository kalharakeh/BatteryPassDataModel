using System.Text.Json;
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Schemas;
using Json.Schema;

namespace BatteryPassWeb.Dpp.EuView;

/// <summary>The EU's four access levels of a passport (battery format 1.0.0): the public view and the three restricted ones.</summary>
public enum EuViewName
{
    Pub,
    Res1,
    Res2,
    Res3,
}

/// <summary>
/// The EU's JSON Schemas for the battery format 1.0.0, IND sub-group (decision 94, package R2), embedded in this assembly
/// (see <c>Dpp/Schemas/eu-batteries-1.0.0/NOTICE.md</c>). Each file is registered under its own <c>$id</c>, so the
/// schemas' references resolve offline; formats (<c>uri</c>, <c>date-time</c>) are checked. Build once and reuse it.
/// </summary>
public sealed class EuSchemas
{
    private const string Repository = "https://repository.product-passport.ec.europa.eu/";

    /// <summary>The files in the order they refer to each other: each one only to files before it.</summary>
    private static readonly string[] Files =
    [
        "common.schema.json", "core.schema.json",
        "pub-batteries.schema.json", "res1-batteries.schema.json", "res2-batteries.schema.json", "res3-batteries.schema.json",
        "pub-ind.schema.json", "res1-ind.schema.json", "res2-ind.schema.json", "res3-ind.schema.json",
    ];

    private static readonly EvaluationOptions Options = new() { OutputFormat = OutputFormat.List, RequireFormatValidation = true };

    private readonly Dictionary<EuViewName, JsonSchema> _views = [];

    private EuSchemas()
    {
        var build = new BuildOptions { SchemaRegistry = new SchemaRegistry() };
        var ids = new List<string>();
        foreach (var file in Files)
        {
            var text = ReadResource(file);
            var id = JsonNode.Parse(text)!["$id"]!.GetValue<string>();
            if (!id.StartsWith(Repository, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"The EU schema {file} has an unexpected $id '{id}'.");
            }

            ids.Add(id);
            var schema = JsonSchema.FromText(text, build, new Uri(id));
            if (file.EndsWith("-ind.schema.json", StringComparison.Ordinal))
            {
                _views[Enum.Parse<EuViewName>(file[..file.IndexOf('-', StringComparison.Ordinal)], ignoreCase: true)] = schema;
            }
        }

        LoadedIds = ids;
    }

    /// <summary>The <c>$id</c> of every embedded schema, in load order.</summary>
    public static IReadOnlyList<string> Ids => Shared.Value.LoadedIds;

    private IReadOnlyList<string> LoadedIds { get; }

    private static readonly Lazy<EuSchemas> Shared = new(() => new EuSchemas());

    /// <summary>The schemas, built once for the whole app.</summary>
    public static EuSchemas Load() => Shared.Value;

    /// <summary>Checks a document against one view's IND schema; empty when it passes.</summary>
    public IReadOnlyList<SchemaIssue> Check(EuViewName view, JsonNode? document) => Evaluate(_views[view], document);

    /// <summary>Checks a combined document (the four views in one object, as the EU's <c>batteries-ind.json</c>) against every view.</summary>
    public IReadOnlyList<SchemaIssue> CheckAll(JsonNode? document) =>
        Enum.GetValues<EuViewName>().SelectMany(view => Check(view, document)).Distinct().ToArray();

    private static IReadOnlyList<SchemaIssue> Evaluate(JsonSchema schema, JsonNode? instance)
    {
        var results = schema.Evaluate(JsonSerializer.SerializeToElement(instance), Options);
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

    private static string ReadResource(string file)
    {
        var name = $"Dpp.Schemas.Eu.{file}";
        using var stream = typeof(EuSchemas).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Embedded EU schema '{name}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
