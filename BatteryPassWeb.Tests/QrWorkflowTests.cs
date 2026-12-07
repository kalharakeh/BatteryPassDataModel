using BatteryPassWeb.Services;

namespace BatteryPassWeb.Tests;

public sealed class QrWorkflowTests
{
    [Fact]
    public void Program_ShouldRegisterQrGenerationService()
    {
        var program = File.ReadAllText(RepoFile("web", "Program.cs"));
        var project = File.ReadAllText(RepoFile("web", "BatteryPassWeb.csproj"));

        Assert.Contains("AddSingleton<PassportQrCodeService>", program);
        Assert.Contains("PackageReference Include=\"QRCoder\"", project);
    }

    [Fact]
    public void QrController_ShouldExposeSvgPreviewAndDownloadRoutes()
    {
        var source = File.ReadAllText(RepoFile("web", "Controllers", "QrController.cs"));

        Assert.Contains("[Route(\"qr\")]", source);
        Assert.Contains("[HttpGet(\"{id}/svg\")]", source);
        Assert.Contains("[HttpGet(\"{id}/download\")]", source);
        Assert.Contains("PassportQrCodeService", source);
        Assert.Contains("links.PassportUrl(battery.Value.Identifier)", source);
        Assert.Contains("image/svg+xml", source);
    }

    [Fact]
    public void PassportQrCodeService_ShouldGenerateSvgForSummaryPayload()
    {
        var source = File.ReadAllText(RepoFile("web", "Services", "PassportQrCodeService.cs"));

        Assert.Contains("using QRCoder", source);
        Assert.Contains("CreateQrCode", source);
        Assert.Contains("SvgQRCode", source);
        Assert.DoesNotContain("bp-qr-battery-mark", source); // a plain code (owner, 7 Dec 2026)
        Assert.DoesNotContain("/latest", source);
        Assert.DoesNotContain("HttpRequest", source);
        Assert.Contains("BuildFileName", source);
    }

    [Fact]
    public void PassportQrCodeService_ShouldDrawAPlainCodeWithNothingInItsCentre()
    {
        // Owner, 7 Dec 2026: the battery drawing in the centre isn't needed; it took part of the error correction.
        var service = new PassportQrCodeService();
        var svg = service.GenerateSvg("https://example.test/did%3Aweb%3Alocal.battery.pass%3Aqr/summary");
        var label = service.GenerateLabelSvg("https://example.test/did%3Aweb%3Alocal.battery.pass%3Aqr/summary");

        Assert.Contains("<svg", svg);
        Assert.DoesNotContain("bp-qr-battery-mark", svg);
        Assert.DoesNotContain("bp-qr-battery-mark", label);
        Assert.Equal(1, svg.Split("<svg").Length - 1); // no second picture inside the code
    }

    [Fact]
    public void PassportSummary_ShouldShowDownloadableQrBesideBatteryImage()
    {
        var hero = File.ReadAllText(RepoFile("web", "Views", "Passport", "_PassportHero.cshtml"));
        var summary = File.ReadAllText(RepoFile("web", "Views", "Passport", "Summary.cshtml"));
        var detail = File.ReadAllText(RepoFile("web", "Views", "Passport", "Detail.cshtml"));

        Assert.Contains("<partial name=\"_PassportHero\"", summary);
        Assert.Contains("<partial name=\"_PassportHero\"", detail);
        Assert.Contains("bp-qr-pop", hero); // the QR code behind its button (owner, 7 Dec 2026)
        Assert.Contains("bp-report-hero-media", hero);
        Assert.Contains("QrHref", hero);
        Assert.Contains("QrDownloadHref", hero);
        Assert.DoesNotContain("Download QR", hero);
        Assert.Contains(".bp-report-hero-qr", File.ReadAllText(RepoFile("web", "wwwroot", "css", "site.css")));
        Assert.DoesNotContain("QR access", hero);
    }

    [Fact]
    public void SummaryReport_ShouldUseThreeColumnHeaderAndImageQrDownload()
    {
        var hero = File.ReadAllText(RepoFile("web", "Views", "Passport", "_PassportHero.cshtml"));
        var qrController = File.ReadAllText(RepoFile("web", "Controllers", "QrController.cs"));
        var css = File.ReadAllText(RepoFile("web", "wwwroot", "css", "site.css"));

        Assert.Contains("bp-summary-identity-grid", hero);
        Assert.Contains("bp-summary-id-panel", hero);
        Assert.Contains("bp-qr-pop", hero);
        Assert.Contains("image/png", qrController);
        Assert.Contains(".bp-summary-identity-grid", css);
        Assert.Contains("@media (max-width: 900px)", css);
    }

    [Fact]
    public void LandingPage_ShouldOpenQrScannerFromInlineSearchIcon()
    {
        var landing = File.ReadAllText(RepoFile("web", "Views", "Home", "Index.cshtml"));
        var home = File.ReadAllText(RepoFile("web", "Controllers", "HomeController.cs"));
        var css = File.ReadAllText(RepoFile("web", "wwwroot", "css", "site.css"));

        Assert.Contains("data-search-form", landing);
        Assert.Contains("data-empty-search-message", landing);
        Assert.Contains("searchWasNotFound", landing);
        Assert.Contains("data-qr-scanner", landing);
        Assert.Contains("data-qr-trigger", landing);
        Assert.Contains("bp-qr-trigger-icon", landing);
        Assert.Contains("data-qr-modal", landing);
        Assert.Contains("data-qr-close", landing);
        Assert.Contains("data-qr-camera", landing);
        Assert.Contains("data-qr-file", landing);
        Assert.Contains("data-qr-video", landing);
        Assert.Contains("BarcodeDetector", landing);
        Assert.Contains("~/lib/jsqr/jsQR.js", landing);
        Assert.Contains("accept=\"image/*,.svg\"", landing);
        Assert.Contains("getUserMedia", landing);
        Assert.Contains("loadQrImage", landing);
        Assert.Contains("detectQrWithFallback", landing);
        Assert.Contains("readQrPixels", landing);
        Assert.Contains("window.jsQR", landing);
        Assert.Contains("getImageData", landing);
        Assert.Contains("URL.createObjectURL", landing);
        Assert.Contains("extractDidFromQr", landing);
        Assert.Contains("QR scan failed", landing);
        Assert.Contains("event.preventDefault()", landing);
        Assert.Contains("ViewData[\"SearchNotFound\"]", home);
        Assert.Contains("return RedirectToAction(nameof(Index));", home);
        Assert.Contains("notFound = \"1\"", home);
        Assert.Contains(".bp-search-input-shell", css);
        Assert.Contains(".bp-qr-trigger", css);
        Assert.Contains(".bp-qr-trigger-icon", css);
        Assert.Contains("z-index: 2", css);
        Assert.Contains(".bp-search-input-shell .bp-qr-trigger", css);
        Assert.Contains("right: 8px;", css);
        Assert.Contains("width: 44px;", css);
        Assert.Contains("min-height: 54px;", css);
        Assert.Contains("padding-right: 66px;", css);
        Assert.Contains(".bp-search-form button:not(.bp-qr-trigger)", css);
        Assert.Contains(".bp-qr-modal", css);
        Assert.Contains(".bp-qr-video", css);
    }

    [Fact]
    public void QrScanner_ShouldShipLocalBrowserIndependentDecoder()
    {
        var decoder = File.ReadAllText(RepoFile("web", "wwwroot", "lib", "jsqr", "jsQR.js"));
        var license = File.ReadAllText(RepoFile("web", "wwwroot", "lib", "jsqr", "LICENSE"));

        Assert.Contains("jsQR", decoder);
        Assert.Contains("webpackUniversalModuleDefinition", decoder);
        Assert.Contains("Apache License", license);
    }

    [Fact]
    public void FollowupQrWorkflow_ShouldRenderInsideReportIdentityHeader()
    {
        var hero = File.ReadAllText(RepoFile("web", "Views", "Passport", "_PassportHero.cshtml"));
        var controller = File.ReadAllText(RepoFile("web", "Controllers", "QrController.cs"));

        Assert.Contains("bp-report-identity-grid", hero);
        Assert.Contains("bp-qr-hover", hero);
        Assert.Contains("PassportPages.QrDownloadHref(Model.Identifier)", hero);
        Assert.Contains("PassportPages.QrHref(Model.Identifier)", hero);
        Assert.DoesNotContain("bp-report-media-code-row", hero);
        Assert.Contains("image/png", controller);
        Assert.Contains("LocateAsync", controller);
    }

    private static string RepoFile(params string[] parts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            var candidate = Path.Combine(new[] { directory.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Could not find repository file: {Path.Combine(parts)}");
    }
}
