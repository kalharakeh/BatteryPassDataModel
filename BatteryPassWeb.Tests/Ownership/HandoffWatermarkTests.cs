using System.Reflection;
using BatteryPassWeb.Tests.Dpp;

namespace BatteryPassWeb.Tests.Ownership;

/// <summary>
/// NOTICE and the watermark of this delivered copy (decision 142, step 5; 142c point 9): the watermark is in NOTICE and, in
/// the compiled program, in three forms: a constant nothing uses, an embedded resource and the assembly's metadata, as is
/// the ownership string.
/// </summary>
public sealed class HandoffWatermarkTests
{
    public const string Watermark = "BPASS-HANDOFF-2026-12-15-66829AD0-94D4-4F05-A4CA-85AF092F6AF4";

    private static readonly Assembly App = typeof(BatteryPassWeb.Configuration.Ownership).Assembly;

    private static string Notice() => System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(DppTestFiles.RepoFile("NOTICE")), @"\s+", " ");

    [Fact]
    public void Notice_ShouldNameTheOwnerAndCarryTheWatermark()
    {
        var notice = Notice();

        Assert.StartsWith("Battery Pass NOTICE", notice, StringComparison.Ordinal);
        Assert.Contains("Copyright (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>", notice, StringComparison.Ordinal);
        Assert.Contains("Licensed to Scania Industrial Batteries AB for its own internal use. See LICENSE.", notice, StringComparison.Ordinal);
        Assert.Contains($"Delivered copy: {Watermark}", notice, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("web/wwwroot/lib/bootstrap/", "MIT")]
    [InlineData("web/wwwroot/lib/jsqr/", "Apache-2.0")]
    [InlineData("web/Dpp/Schemas/eu-batteries-1.0.0/", "EUPL-1.2")]
    [InlineData("web/Dpp/Schemas/v2.0.1/", "CC BY 4.0")]
    public void Notice_ShouldListTheThirdPartyPartsUnderTheirOwnLicences(string folder, string licence)
    {
        var notice = Notice();

        Assert.Contains(folder, notice, StringComparison.Ordinal);
        Assert.Contains(licence, notice, StringComparison.Ordinal);
    }

    [Fact]
    public void Notice_ShouldSayTheDataModelIsNoLongerPartOfTheApp()
    {
        Assert.Contains("Earlier versions of this repository contained the BatteryPass Data Model (CC-BY-4.0); it is no longer part of this app.", Notice(), StringComparison.Ordinal);
    }

    [Fact]
    public void Watermark_ShouldBeAConstantThatNothingUses()
    {
        var field = App.GetType("BatteryPassWeb.Configuration.HandoffWatermark")!.GetField("Value", BindingFlags.Public | BindingFlags.Static)!;

        Assert.True(field.IsLiteral);
        Assert.Equal(Watermark, field.GetRawConstantValue());
        var source = File.ReadAllText(DppTestFiles.RepoFile("web", "Configuration", "HandoffWatermark.cs"));
        Assert.Contains($"public const string Value = \"{Watermark}\";", source, StringComparison.Ordinal);
    }

    [Fact]
    public void OwnershipStringAndWatermark_ShouldBeAnEmbeddedResource()
    {
        using var stream = App.GetManifestResourceStream("BatteryPassWeb.Authorship.txt");
        Assert.NotNull(stream);
        var text = new StreamReader(stream!).ReadToEnd();

        Assert.Contains(BatteryPassWeb.Configuration.Ownership.Copyright, text, StringComparison.Ordinal);
        Assert.Contains(Watermark, text, StringComparison.Ordinal);
    }

    [Fact]
    public void OwnershipStringAndWatermark_ShouldBeInTheAssemblysMetadata()
    {
        var metadata = App.GetCustomAttributes<AssemblyMetadataAttribute>().ToDictionary(attribute => attribute.Key, attribute => attribute.Value);

        Assert.Equal(BatteryPassWeb.Configuration.Ownership.Copyright, metadata["Authorship"]);
        Assert.Equal(Watermark, metadata["Handoff"]);
    }
}
