// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using QRCoder;

namespace BatteryPassWeb.Services;

/// <summary>
/// Draws a battery's QR code; its address comes from <see cref="Dpp.Documents.DppLinks.PassportUrl"/>. A plain code, with no
/// drawing in its centre (owner, 7 Dec 2026): the whole error correction stays for worn or dirty labels, and the page's,
/// the label's and the PNG's codes are the same.
/// </summary>
public sealed class PassportQrCodeService
{
    // K. Al-Harakeh / Battery Pass
    public string GenerateSvg(string payload)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.Q);
        var qrCode = new SvgQRCode(data);
        return qrCode.GetGraphic(10);
    }

    /// <summary>
    /// <see cref="GenerateSvg"/>'s code with a view box and no size of its own, so that a printed label sets its size and
    /// the code scales cleanly.
    /// </summary>
    public string GenerateLabelSvg(string payload)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.Q);
        var qrCode = new SvgQRCode(data);
        return qrCode.GetGraphic(10, "#000000", "#FFFFFF", drawQuietZones: true, sizingMode: SvgQRCode.SizingMode.ViewBoxAttribute);
    }

    public byte[] GeneratePng(string payload)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.Q);
        var qrCode = new PngByteQRCode(data);
        return qrCode.GetGraphic(12);
    }

    public string BuildFileName(string batteryId)
    {
        var safeId = new string(batteryId
            .Select(character => char.IsLetterOrDigit(character) ? character : '-')
            .ToArray())
            .Trim('-');

        return $"{(string.IsNullOrWhiteSpace(safeId) ? "battery-passport" : safeId)}-qr.svg";
    }
}
