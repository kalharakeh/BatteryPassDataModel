using System.Text;
using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Ownership;

/// <summary>
/// Every product source file starts with the owner's two-line copyright header (decision 142, step 4), in its own comment
/// syntax: the app's C# and Razor files, its own scripts and styles, and the tools. Never the BatteryPass data model (others'
/// work, CC-BY-4.0), the vendored libraries, the tests, generated files or the schemas.
/// </summary>
public sealed class SourceHeaderTests
{
    public const string Line1 = "Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.";
    public const string Line2 = "Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.";

    private static readonly string[] SkippedFolders = ["bin", "obj", "node_modules", "TestResults"];

    internal static string RepoRoot() => Path.GetDirectoryName(Path.GetDirectoryName(DppTestFiles.RepoFile("web", "Program.cs")))!;

    internal static IReadOnlyList<string> ProductFiles()
    {
        var root = RepoRoot();
        bool Kept(string path) => !Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(part => SkippedFolders.Contains(part, StringComparer.OrdinalIgnoreCase));
        var web = Path.Combine(root, "web");
        var lib = Path.Combine(web, "wwwroot", "lib") + Path.DirectorySeparatorChar;
        var files = new List<string>();
        files.AddRange(Directory.EnumerateFiles(web, "*.cs", SearchOption.AllDirectories));
        files.AddRange(Directory.EnumerateFiles(web, "*.cshtml", SearchOption.AllDirectories));
        files.AddRange(Directory.EnumerateFiles(Path.Combine(web, "wwwroot"), "*.js", SearchOption.AllDirectories));
        files.AddRange(Directory.EnumerateFiles(Path.Combine(web, "wwwroot"), "*.css", SearchOption.AllDirectories));
        files.AddRange(Directory.EnumerateFiles(Path.Combine(root, "tools"), "*.cs", SearchOption.AllDirectories));
        files.AddRange(Directory.EnumerateFiles(Path.Combine(root, "tools"), "*.ps1", SearchOption.AllDirectories));
        return files.Where(Kept).Where(path => !path.StartsWith(lib, StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToList();
    }

    internal static (string First, string Second) Expected(string path) => Path.GetExtension(path) switch
    {
        ".cs" or ".js" => ($"// {Line1}", $"// {Line2}"),
        ".css" => ($"/* {Line1} */", $"/* {Line2} */"),
        ".cshtml" => ($"@* {Line1} *@", $"@* {Line2} *@"),
        ".ps1" => ($"# {Line1}", $"# {Line2}"),
        var other => throw new InvalidOperationException(other),
    };

    [Fact]
    public void EveryProductSourceFile_ShouldStartWithTheCopyrightHeader()
    {
        var files = ProductFiles();
        var root = RepoRoot();

        Assert.True(files.Count >= 350, $"only {files.Count} product files found");
        var missing = files.Where(path =>
        {
            var lines = File.ReadLines(path, Encoding.UTF8).Take(2).ToArray();
            var (first, second) = Expected(path);
            return lines.Length < 2 || lines[0].TrimStart('﻿') != first || lines[1] != second;
        }).Select(path => Path.GetRelativePath(root, path)).ToList();

        Assert.True(missing.Count == 0, $"{missing.Count} product files lack the header: {string.Join(", ", missing.Take(20))}");
    }

    [Fact]
    public void Header_ShouldKeepEachFilesByteOrderMarkAndLineEndings()
    {
        foreach (var path in ProductFiles())
        {
            var bytes = File.ReadAllBytes(path);
            var start = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? 3 : 0;
            Assert.False(bytes.AsSpan(start).StartsWith(Encoding.UTF8.Preamble), $"{path}: a second byte order mark");
            var text = Encoding.UTF8.GetString(bytes, start, bytes.Length - start);
            var crlf = text.Split("\r\n").Length - 1;
            var lf = text.Split('\n').Length - 1 - crlf;
            Assert.True(crlf == 0 || lf == 0, $"{path}: mixed line endings ({crlf} CRLF, {lf} LF)");
        }
    }

    [Fact]
    public void OthersWork_ShouldNotCarryTheHeader()
    {
        var root = RepoRoot();
        var others = Directory.EnumerateFiles(Path.Combine(root, "BatteryPass"), "*", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "web", "wwwroot", "lib"), "*", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "web", "Dpp", "Schemas"), "*.json", SearchOption.AllDirectories));

        var marked = others.Where(path => File.ReadAllText(path).Contains("Kassem Al-Harakeh", StringComparison.Ordinal)).ToList();

        Assert.Empty(marked);
    }
}
