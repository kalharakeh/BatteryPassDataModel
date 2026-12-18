// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
namespace BatteryPassWeb.Dpp.Loading;

/// <summary>
/// The empty product data workbook, as it was sent to the owner on 13 November 2026 with the rows of the EU's values
/// added (package R1), kept with the app so that the page can hand it out and a test can keep it in step with the
/// catalogue. A workbook without those rows still loads: a missing row changes nothing.
/// </summary>
public static class LoadTemplate
{
    // Battery Pass · Kassem Al-Harakeh
    /// <summary>The name the file was sent under, and is downloaded as.</summary>
    public const string FileName = "Core family - data to fill.xlsx";

    private const string ResourceName = "Dpp.Loading.core-family-data-to-fill.xlsx";

    /// <summary>The file's bytes.</summary>
    public static byte[] Bytes()
    {
        using var stream = typeof(LoadTemplate).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The empty product data workbook ({ResourceName}) isn't in the app.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
