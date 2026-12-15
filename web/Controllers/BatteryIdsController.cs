// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Globalization;
using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BatteryPassWeb.Controllers;

/// <summary>The release form as typed, kept when a release is refused.</summary>
public sealed record ReleaseForm(string? Reference, string? ModelId, IReadOnlyList<IdRange> Ranges, string? List, bool IsTest = false)
{
    // Kassem Al-Harakeh, Battery Pass, 2026.
    public static readonly ReleaseForm Empty = new(null, null, [new IdRange(null, null, null)], null);
}

/// <summary>The "Battery IDs" page's tabs (6d-2b): the releases (first), all IDs, and the release form.</summary>
public static class BatteryIdsTabs
{
    // Original work of Kassem Al-Harakeh.
    public const string Releases = "releases";
    public const string Ids = "ids";
    public const string New = "new";

    public static string Of(string? tab) => tab is Ids or New ? tab : Releases;
}

/// <summary>
/// What every tab of the "Battery IDs" page shows: the summary of the real and test IDs and the settings' state, then the chosen
/// tab's content. Unless "Show voided" is ticked (6d-4), <see cref="Releases"/> leaves out the releases whose IDs are all
/// voided (<see cref="HiddenReleases"/>), and All IDs its voided IDs (<see cref="HiddenVoidedIds"/>).
/// </summary>
public sealed record BatteryIdsPage(
    string Tab,
    IReadOnlyDictionary<string, int> Counts,
    IReadOnlyList<string> MissingSettings,
    IReadOnlyList<ReleaseSummary> Releases,
    IReadOnlyDictionary<string, string> Models,
    ReleaseForm Form,
    ReleaseResult? Refusal,
    IReadOnlyList<ReleasedBatteryId> Items,
    int Total,
    ReleasedIdFilter Filter,
    int HiddenVoidedIds = 0,
    int HiddenReleases = 0)
{
    // Battery Pass code by Kassem Al-Harakeh - see LICENSE.
    /// <summary>The test IDs by status, beside the real ones in <see cref="Counts"/> (finding U18).</summary>
    public IReadOnlyDictionary<string, int> TestCounts { get; init; } = new Dictionary<string, int>(StringComparer.Ordinal);

    /// <summary>The most rows a list shows; the export has them all.</summary>
    public const int MaxRows = 200;

    public string ModelName(string? modelId) => modelId is null ? "Any model" : Models.GetValueOrDefault(modelId, modelId);
}

/// <summary>One release's page (6d-2b): what it is, its export, and its IDs.</summary>
public sealed record ReleasePage(ReleaseSummary Release, IReadOnlyList<ReleasedBatteryId> Items, IReadOnlyDictionary<string, string> Models, bool JustReleased)
{
    // Original work of Kassem Al-Harakeh.
    public string ModelName(string? modelId) => modelId is null ? "Any model" : Models.GetValueOrDefault(modelId, modelId);
}

/// <summary>One label: its serial number, model (null for any model), the address its QR code holds, and the code.</summary>
public sealed record QrLabel(string SerialNumber, string? Model, string Address, string Svg);

/// <summary>
/// The "Print labels" page (decision 96): one release's labels (<see cref="Reference"/> names it) or those of All IDs as
/// shown (<see cref="Query"/> asks for the same list again). A large set comes in parts of <see cref="PerPart"/>.
/// </summary>
public sealed record LabelsPage(string? Reference, string Query, string BackHref, IReadOnlyList<QrLabel> Labels, int Total, int Part, int Parts, int Voided, int Tests)
{
    // This type belongs to Battery Pass (Kassem Al Harakeh).
    /// <summary>The most labels one page holds, so that it stays quick to draw and to print.</summary>
    public const int PerPart = 600;

    /// <summary>The number of this part's first label among them all, counted from 1.</summary>
    public int First => ((Part - 1) * PerPart) + 1;
}

/// <summary>
/// The team's "Battery IDs" page (step 6d; reorganised in 6d-2b after the owner's trial): serial numbers released in
/// advance, each with its battery ID, so labels can be printed before the batteries are made. Team only.
/// </summary>
[Authorize(Policy = "AdminOnly")]
[Route("admin/battery-ids")]
public sealed class BatteryIdsController(BatteryIdPool pool, DppStore store) : Controller
{
    // Battery Pass code by Kassem Al-Harakeh - see LICENSE.
    public const string ReleaseDialog = "void-unused-dialog";

    [HttpGet("")]
    public async Task<IActionResult> Index(
        [FromQuery] string? tab,
        [FromQuery] string? status,
        [FromQuery] string? release,
        [FromQuery] string? model,
        [FromQuery] string? q,
        [FromQuery] bool demo,
        [FromQuery] bool voided,
        CancellationToken cancellationToken) =>
        View(await PageAsync(BatteryIdsTabs.Of(tab), ReleaseForm.Empty, null, new ReleasedIdFilter(status, release, model, q, demo, voided), cancellationToken));

    [HttpGet("releases/{releaseId}")]
    public async Task<IActionResult> Release(string releaseId, [FromQuery] bool released, CancellationToken cancellationToken)
    {
        if (await pool.ReleaseAsync(releaseId, cancellationToken) is not { } summary)
        {
            return NotFound();
        }

        var items = await pool.ListAsync(new ReleasedIdFilter(Reference: releaseId, Voided: true), cancellationToken); // the full record
        return View(new ReleasePage(summary, items, await ModelsAsync(cancellationToken), released));
    }

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReleaseIds(
        [FromForm] string? reference,
        [FromForm] string? modelId,
        [FromForm] string[]? start,
        [FromForm] string[]? end,
        [FromForm] string[]? quantity,
        [FromForm] string? list,
        CancellationToken cancellationToken)
    {
        var count = new[] { start?.Length ?? 0, end?.Length ?? 0, quantity?.Length ?? 0 }.Max();
        var ranges = Enumerable.Range(0, count)
            .Select(index => new IdRange(At(start, index), At(end, index), At(quantity, index)))
            .ToArray();
        // Decision 67: "Test IDs" ticked releases IDs marked TEST, never real ones, which resetting or clearing the demo data removes.
        var isTest = Request.HasFormContentType && Request.Form["isTest"] == "true";
        var result = await pool.ReleaseAsync(Who, new ReleaseRequest(reference, isTest ? null : modelId, ranges, list, IsDemo: isTest), cancellationToken); // test IDs are for any model (round two E)
        if (result.Done && isTest)
        {
            TempData[ProductDataController.StatusKey] = $"Released {result.Released.ToString(CultureInfo.InvariantCulture)} test battery {(result.Released == 1 ? "ID" : "IDs")}. They contain TEST and are counted apart from the real ones. \"Clear demo data\" on the Clusters tab removes them, with the test batteries made from them.";
            return Redirect($"/admin/battery-ids/releases/{Uri.EscapeDataString(result.ReleaseId!)}?released=true");
        }

        if (result.Done)
        {
            // Straight to the new release, its export at the top, for the labels (the owner, 6d-2b).
            TempData[ProductDataController.StatusKey] = $"Released {result.Released.ToString(CultureInfo.InvariantCulture)} battery {(result.Released == 1 ? "ID" : "IDs")}. Export them to Excel for the labels.";
            return Redirect($"/admin/battery-ids/releases/{Uri.EscapeDataString(result.ReleaseId!)}?released=true");
        }

        if (result.Problems.Count == 0)
        {
            ViewData[ProductDataController.ErrorKey] = $"Nothing was released: {result.Problem}."; // a listed refusal says it in its own box
        }

        var form = new ReleaseForm(reference, modelId, ranges.Length == 0 ? ReleaseForm.Empty.Ranges : ranges, list, isTest);
        Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
        return View(nameof(Index), await PageAsync(BatteryIdsTabs.New, form, result, new ReleasedIdFilter(), cancellationToken));
    }

    [HttpPost("void")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Void([FromForm] string? serialNumber, [FromForm] string? reason, [FromForm] string? returnTo, CancellationToken cancellationToken)
    {
        var problem = await pool.VoidAsync(Who, serialNumber ?? string.Empty, reason, cancellationToken);
        Message(problem is null ? $"Battery ID {serialNumber} is voided. It stays listed and is never used again." : null, problem is null ? null : $"It wasn't voided: {problem}.");
        return Redirect(Back(returnTo));
    }

    [HttpPost("void-unused")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> VoidUnused([FromForm] string? releaseId, [FromForm] string? reason, [FromForm] string? returnTo, CancellationToken cancellationToken)
    {
        var (voided, problem) = await pool.VoidUnusedAsync(Who, releaseId ?? string.Empty, reason, cancellationToken);
        Message(problem is null ? $"{voided.ToString(CultureInfo.InvariantCulture)} unused battery {(voided == 1 ? "ID is" : "IDs are")} voided." : null, problem is null ? null : $"Nothing was voided: {problem}.");
        return Redirect(Back(returnTo));
    }

    /// <summary>
    /// The IDs as an Excel file: one release's (<paramref name="release"/>, with <paramref name="voided"/> for all of
    /// them), or All IDs as shown.
    /// </summary>
    [HttpGet("export")]
    public async Task<IActionResult> Export(
        [FromQuery] string? status,
        [FromQuery] string? release,
        [FromQuery] string? model,
        [FromQuery] string? q,
        [FromQuery] bool demo,
        [FromQuery] bool voided,
        CancellationToken cancellationToken)
    {
        var items = await pool.ListAsync(new ReleasedIdFilter(status, release, model, q, demo, voided), cancellationToken);
        var name = release is { Length: > 0 } && await pool.ReleaseAsync(release, cancellationToken) is { } summary ? FileWord(summary.Reference) : "all";
        var models = await store.ListAsync<BatteryModel>(cancellationToken);
        return File(BatteryIdPool.Export(items, Names(models), models), XlsxWriter.ContentType, $"battery-ids-{name}-{DateTime.UtcNow:yyyy-MM-dd}.xlsx");
    }

    /// <summary>
    /// Labels to print (decision 96): one release's IDs, or All IDs as shown, as the export lists them, but none for a
    /// voided ID or a test ID. Each code holds its ID's address as it was released, the export's "QR code address".
    /// </summary>
    [HttpGet("labels")]
    public async Task<IActionResult> Labels(
        [FromQuery] string? status,
        [FromQuery] string? release,
        [FromQuery] string? model,
        [FromQuery] string? q,
        [FromQuery] bool demo,
        [FromQuery] bool voided,
        [FromQuery] int part,
        [FromServices] PassportQrCodeService qrCodes,
        CancellationToken cancellationToken)
    {
        ReleaseSummary? summary = null;
        if (release is { Length: > 0 } && (summary = await pool.ReleaseAsync(release, cancellationToken)) is null)
        {
            return NotFound();
        }

        var items = await pool.ListAsync(new ReleasedIdFilter(status, release, model, q, demo, voided), cancellationToken);
        var usable = items.Where(item => item.Status != ReleasedIdStatuses.Voided).ToArray();
        var printable = usable.Where(item => !BatteryIdPool.IsForTests(item)).ToArray();
        var parts = Math.Max(1, (printable.Length + LabelsPage.PerPart - 1) / LabelsPage.PerPart);
        var shown = Math.Clamp(part, 1, parts);
        var models = await store.ListAsync<BatteryModel>(cancellationToken);
        var names = Names(models);
        var labels = printable.Skip((shown - 1) * LabelsPage.PerPart).Take(LabelsPage.PerPart)
            .Select(item => new QrLabel(
                item.SerialNumber,
                BatteryIdPool.ModelIdOf(item, models) is { } modelId ? names.GetValueOrDefault(modelId, modelId) : null,
                item.Identifier,
                qrCodes.GenerateLabelSvg(item.Identifier)))
            .ToArray();
        var query = Query(("status", status), ("release", release), ("model", model), ("q", q), ("demo", demo ? "true" : null), ("voided", voided ? "true" : null));
        var back = summary is null
            ? $"/admin/battery-ids?{Query(("tab", BatteryIdsTabs.Ids))}{(query.Length > 0 ? "&" + query : null)}"
            : $"/admin/battery-ids/releases/{Uri.EscapeDataString(summary.ReleaseId)}";
        return View(new LabelsPage(summary?.Reference, query, back, labels, printable.Length, shown, parts, items.Count - usable.Length, usable.Length - printable.Length));
    }

    /// <summary>A query string of the parts that have a value.</summary>
    private static string Query(params (string Name, string? Value)[] parts) =>
        string.Join('&', parts.Where(part => !string.IsNullOrEmpty(part.Value)).Select(part => $"{part.Name}={Uri.EscapeDataString(part.Value!)}"));

    private async Task<BatteryIdsPage> PageAsync(string tab, ReleaseForm form, ReleaseResult? refusal, ReleasedIdFilter filter, CancellationToken cancellationToken)
    {
        var all = tab == BatteryIdsTabs.Ids ? await pool.ListAsync(filter, cancellationToken) : [];
        var hiddenIds = tab == BatteryIdsTabs.Ids && !filter.ShowsVoided ? (await pool.ListAsync(filter with { Voided = true }, cancellationToken)).Count - all.Count : 0;
        var releases = await pool.ReleasesAsync(cancellationToken);
        var shown = filter.ShowsVoided ? releases : releases.Where(release => !release.AllVoided).ToArray();
        var counts = await pool.CountsAsync(cancellationToken); // finding U18: real and test IDs apart
        return new BatteryIdsPage(
            tab,
            counts.Real,
            pool.MissingSettings,
            shown,
            await ModelsAsync(cancellationToken),
            form,
            refusal,
            all.Take(BatteryIdsPage.MaxRows).ToArray(),
            all.Count,
            filter,
            hiddenIds,
            releases.Count - shown.Count)
        { TestCounts = counts.Test };
    }

    private async Task<IReadOnlyDictionary<string, string>> ModelsAsync(CancellationToken cancellationToken) =>
        Names(await store.ListAsync<BatteryModel>(cancellationToken));

    /// <summary>The models' names by their ID, in the names' order.</summary>
    private static IReadOnlyDictionary<string, string> Names(IReadOnlyList<BatteryModel> models) =>
        models.OrderBy(model => model.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(model => model.Id, model => model.Name, StringComparer.Ordinal);

    /// <summary>A reference as part of a file name: letters, digits and dashes.</summary>
    private static string FileWord(string reference) =>
        new string(reference.Select(letter => char.IsAsciiLetterOrDigit(letter) ? letter : '-').ToArray()).Trim('-') is { Length: > 0 } word ? word : "release";

    private void Message(string? status, string? error)
    {
        if (status is not null)
        {
            TempData[ProductDataController.StatusKey] = status;
        }

        if (error is not null)
        {
            TempData[ProductDataController.ErrorKey] = error;
        }
    }

    private static string Back(string? returnTo) =>
        returnTo is { Length: > 0 } back && back.StartsWith("/admin/battery-ids", StringComparison.Ordinal) && !back.StartsWith("//", StringComparison.Ordinal) ? back : "/admin/battery-ids";

    private static string? At(string[]? values, int index) => values is not null && index < values.Length ? values[index] : null;

    private string Who => Services.AccessControlService.CurrentEmail(User) is { Length: > 0 } email ? email : "admin";
}
