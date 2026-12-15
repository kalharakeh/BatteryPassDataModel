// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace BatteryPassWeb.Configuration;

/// <summary>
/// What the start-up self-check found (decisions 142c point 8 and 142d): the authorship notices that are missing, if any.
/// It is worked out once at start and kept; it never stops, slows or changes the app. When something is missing, the log
/// says so at every start and the team and customer admins see one line at the top of their pages and on the About page.
/// </summary>
public sealed class AuthorshipState
{
    // Author: Kassem Al-Harakeh.
    public const string Notice = "The authorship notices in this copy of Battery Pass have been altered. See LICENSE.";

    public static readonly AuthorshipState Intact = new([]);

    public AuthorshipState(IReadOnlyList<string> missing) => Missing = missing;

    /// <summary>The notices that weren't found, in words ("the watermark", "LICENSE"); empty when all are there.</summary>
    public IReadOnlyList<string> Missing { get; }

    public bool Altered => Missing.Count > 0;

    /// <summary>The start-up log's warning; null when nothing is missing.</summary>
    public string? Warning => Altered ? $"WARNING: {Notice} Missing or changed: {string.Join(", ", Missing)}." : null;
}

/// <summary>
/// Where each notice was found in the running program and beside it: the constants, the embedded resource, the assembly's
/// metadata, and LICENSE and NOTICE in the content root or the program's folder.
/// </summary>
public sealed record AuthorshipEvidence(
    string? OwnershipString,
    string? Watermark,
    string? Resource,
    string? MetadataAuthorship,
    string? MetadataHandoff,
    string? License,
    string? Notice)
{
    // Battery Pass - K. Al-Harakeh
    public const string ResourceName = "BatteryPassWeb.Authorship.txt";

    /// <summary>Reads the evidence from the program and the folders it runs from (each file is taken from the first folder that has it).</summary>
    public static AuthorshipEvidence Read(Assembly program, IEnumerable<string?> folders)
    {
        var places = folders.Where(folder => !string.IsNullOrWhiteSpace(folder)).Select(folder => folder!).ToArray();
        var metadata = program.GetCustomAttributes<AssemblyMetadataAttribute>().GroupBy(attribute => attribute.Key).ToDictionary(group => group.Key, group => group.First().Value);
        return new AuthorshipEvidence(
            Constant(program, "BatteryPassWeb.Configuration.Ownership", "Copyright"),
            Constant(program, "BatteryPassWeb.Configuration.HandoffWatermark", "Value"),
            ResourceText(program),
            metadata.GetValueOrDefault("Authorship"),
            metadata.GetValueOrDefault("Handoff"),
            FileText(places, "LICENSE"),
            FileText(places, "NOTICE"));
    }

    private static string? Constant(Assembly program, string type, string name)
    {
        try
        {
            return program.GetType(type)?.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetRawConstantValue() as string;
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or TypeLoadException)
        {
            return null;
        }
    }

    private static string? ResourceText(Assembly program)
    {
        using var stream = program.GetManifestResourceStream(ResourceName);
        return stream is null ? null : new StreamReader(stream, Encoding.UTF8).ReadToEnd();
    }

    private static string? FileText(IEnumerable<string> folders, string name)
    {
        foreach (var folder in folders)
        {
            var path = Path.Combine(folder, name);
            try
            {
                if (File.Exists(path))
                {
                    return File.ReadAllText(path);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A file that can't be read counts as missing; the check itself never fails the start.
            }
        }

        return null;
    }
}

/// <summary>Judges the evidence against the values it must hold (kept here as SHA-256 hashes, not as text).</summary>
public static class AuthorshipCheck
{
    // Kassem Al-Harakeh · Battery Pass
    private const string OwnershipHash = "8fd8d226ebdafffae662fd034f87dc6411ed65a45f5fa73f21e160dd374f0b9c";
    private const string WatermarkHash = "a81b27523ec0601901fa61ffda7011ca46880f82364c73e47d50a4c547d5e461";

    public const string OwnerName = "Kassem Al-Harakeh";

    public static AuthorshipState Judge(AuthorshipEvidence evidence)
    {
        var missing = new List<string>();
        if (!Holds(evidence.OwnershipString, OwnershipHash))
        {
            missing.Add("the ownership string");
        }

        if (!Holds(evidence.Watermark, WatermarkHash))
        {
            missing.Add("the watermark");
        }

        if (evidence.Resource is not { } resource || !HoldsLine(resource, OwnershipHash) || !Contains(resource, WatermarkHash))
        {
            missing.Add("the embedded resource");
        }

        if (!Holds(evidence.MetadataAuthorship, OwnershipHash) || !Holds(evidence.MetadataHandoff, WatermarkHash))
        {
            missing.Add("the assembly metadata");
        }

        if (evidence.License is not { } license || !license.Contains(OwnerName, StringComparison.Ordinal))
        {
            missing.Add("LICENSE");
        }

        if (evidence.Notice is not { } notice || !notice.Contains(OwnerName, StringComparison.Ordinal) || !Contains(notice, WatermarkHash))
        {
            missing.Add("NOTICE");
        }

        return missing.Count == 0 ? AuthorshipState.Intact : new AuthorshipState(missing);
    }

    /// <summary>The check at start, for the content root and the program's own folder (the two are one on the server).</summary>
    public static AuthorshipState AtStart(string contentRoot)
    {
        try
        {
            return Judge(AuthorshipEvidence.Read(typeof(AuthorshipCheck).Assembly, [contentRoot, AppContext.BaseDirectory]));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Whatever goes wrong, the app starts as usual; the log says what was found.
            return new AuthorshipState([$"the check itself ({exception.GetType().Name})"]);
        }
    }

    /// <summary>
    /// Whether a page shows the notice: only when something is missing, only to the team and customer admins signed in, and
    /// never on the public passport pages (/dpp/…).
    /// </summary>
    public static bool ShowNotice(AuthorshipState? state, ClaimsPrincipal? user, PathString path) =>
        state is { Altered: true }
        && user?.Identity?.IsAuthenticated == true
        && (user.IsInRole(BatteryPassWeb.Services.AccessControlService.RoleAdmin) || user.IsInRole(BatteryPassWeb.Services.AccessControlService.RoleClusterAdmin))
        && !path.StartsWithSegments("/dpp");

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static bool Holds(string? value, string hash) => value is not null && Hash(value) == hash;

    private static bool HoldsLine(string text, string hash) => text.Split('\n').Any(line => Hash(line.TrimEnd('\r')) == hash);

    /// <summary>Whether a text holds the watermark: any word of it ("BPASS-HANDOFF-…") whose hash is the watermark's.</summary>
    private static bool Contains(string text, string hash) =>
        text.Split([' ', '\n', '\r', '\t', ':'], StringSplitOptions.RemoveEmptyEntries).Any(word => Hash(word) == hash);
}
