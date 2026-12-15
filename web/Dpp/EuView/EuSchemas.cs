// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Text.Json;
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Schemas;
using Json.Schema;

namespace BatteryPassWeb.Dpp.EuView;

/// <summary>The EU's four access levels of a passport (battery format 1.0.0): the public view and the three restricted ones.</summary>
public enum EuViewName
{
    // Designed and written by Kassem Al-Harakeh.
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
    /* Battery Pass - Kassem Al-Harakeh */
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
    private readonly Dictionary<EuViewName, string> _viewIds = [];
    private readonly Dictionary<string, JsonObject> _documents = new(StringComparer.Ordinal);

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
            _documents[id] = JsonNode.Parse(text)!.AsObject();
            var schema = JsonSchema.FromText(text, build, new Uri(id));
            if (file.EndsWith("-ind.schema.json", StringComparison.Ordinal))
            {
                var view = Enum.Parse<EuViewName>(file[..file.IndexOf('-', StringComparison.Ordinal)], ignoreCase: true);
                _views[view] = schema;
                _viewIds[view] = id;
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

    /// <summary>
    /// Item 2 of package R2: the places (JSON pointers) where a document has a field its view's schema (or the core
    /// schema, whose fields every view may carry) doesn't name, at any depth. The JSON Schemas allow extra fields at the top, but the EU's shapes reject them (SEM-COM-MSG-013), so the EU
    /// view must carry none. A language map's keys are languages, not fields, and are never counted.
    /// </summary>
    public IReadOnlyList<string> Undeclared(EuViewName view, JsonNode? document)
    {
        var found = new List<string>();
        Walk(document, [(_documents[_viewIds[view]], _viewIds[view]), Core], string.Empty, found);
        return found;
    }

    /// <summary>The places where a combined document (the four views in one) has a field none of the four views names.</summary>
    public IReadOnlyList<string> UndeclaredInAny(JsonNode? document)
    {
        var found = new List<string>();
        Walk(document, [.. _viewIds.Values.Select(id => (_documents[id], id)), Core], string.Empty, found);
        return found;
    }

    /// <summary>The core fields (the passport's IDs, status and release addresses), which every view may carry, as the EU's examples do.</summary>
    private (JsonObject Node, string Base) Core => (_documents[CoreId], CoreId);

    private const string CoreId = Repository + "core/1.0.0/schemas/core.schema.json";

    private void Walk(JsonNode? instance, IReadOnlyList<(JsonObject Node, string Base)> schemas, string pointer, List<string> found)
    {
        var expanded = Expand(schemas);
        if (instance is JsonObject parent)
        {
            var declaring = expanded.Where(schema => schema.Node["properties"] is JsonObject).ToArray();
            if (declaring.Length == 0)
            {
                return; // a map whose keys aren't fields (a language map)
            }

            foreach (var (name, value) in parent)
            {
                var place = $"{pointer}/{name.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal)}";
                var property = declaring
                    .Select(schema => (Node: schema.Node["properties"]![name] as JsonObject, schema.Base))
                    .Where(schema => schema.Node is not null)
                    .Select(schema => (schema.Node!, schema.Base))
                    .ToArray();
                if (property.Length == 0)
                {
                    found.Add(place);
                }
                else
                {
                    Walk(value, property, place, found);
                }
            }
        }
        else if (instance is JsonArray items)
        {
            var itemSchemas = expanded.Where(schema => schema.Node["items"] is JsonObject).Select(schema => ((JsonObject)schema.Node["items"]!, schema.Base)).ToArray();
            for (var index = 0; index < items.Count && itemSchemas.Length > 0; index++)
            {
                Walk(items[index], itemSchemas, $"{pointer}/{index}", found);
            }
        }
    }

    /// <summary>The schemas and every schema they take in by <c>$ref</c> and <c>allOf</c>, each once.</summary>
    private List<(JsonObject Node, string Base)> Expand(IReadOnlyList<(JsonObject Node, string Base)> schemas)
    {
        var all = new List<(JsonObject Node, string Base)>();
        var seen = new HashSet<JsonObject>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<(JsonObject Node, string Base)>(schemas);
        while (queue.TryDequeue(out var schema))
        {
            if (!seen.Add(schema.Node))
            {
                continue;
            }

            all.Add(schema);
            if (schema.Node["$ref"]?.GetValue<string>() is { } reference)
            {
                queue.Enqueue(Resolve(reference, schema.Base));
            }

            foreach (var part in schema.Node["allOf"] as JsonArray ?? [])
            {
                if (part is JsonObject inner)
                {
                    queue.Enqueue((inner, schema.Base));
                }
            }
        }

        return all;
    }

    private (JsonObject Node, string Base) Resolve(string reference, string baseId)
    {
        var hash = reference.IndexOf('#', StringComparison.Ordinal);
        var id = hash < 0 ? reference : hash == 0 ? baseId : reference[..hash];
        JsonNode node = _documents.TryGetValue(id, out var document) ? document : throw new InvalidOperationException($"The EU schema {id} isn't embedded.");
        foreach (var name in (hash < 0 ? string.Empty : reference[(hash + 1)..]).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            node = node[name.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal)] ?? throw new InvalidOperationException($"The EU schema reference {reference} leads nowhere.");
        }

        return (node.AsObject(), id);
    }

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
