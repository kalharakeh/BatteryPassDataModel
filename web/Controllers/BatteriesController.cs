// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Globalization;
using BatteryPassWeb.Configuration;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Uploads;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BatteryPassWeb.Controllers;

/// <summary>
/// The team's batteries pages (design 12 and 14, step 2d-2): the list, a new battery and the battery page. They replace
/// the old "Batteries" admin pages under the same menu entry. Passport values go through the save pipeline.
/// </summary>
[Authorize(Policy = "AdminOnly")]
[Route("admin/batteries")]
public sealed class BatteriesController(BatteryPages pages, DocumentService documents, StatusPages status, PassportMarks marks, UploadPages uploads) : Controller
{
    // K. Al-Harakeh / Battery Pass
    /// <summary>Which card of the battery page a message belongs to, so it shows where the action was taken.</summary>
    public const string CardKey = "BatteryCard";

    public const string CardStatusKey = "BatteryCardStatus";

    public const string CardErrorKey = "BatteryCardError";

    /// <summary>Neutral information in a card ("Nothing changed."): neither a success nor a problem.</summary>
    public const string CardInfoKey = "BatteryCardInfo";

    /// <summary>The live-values form's field with the time the values were measured, in the page's time zone.</summary>
    public const string MeasuredAtField = "measuredAt";

    /// <summary>The browser's offset from UTC, in minutes east, for the typed "measured at" (H1 round two); the page's script fills it.</summary>
    public const string MeasuredAtOffsetField = "measuredAtOffset";

    /// <param name="registry">"missing": only the published real batteries not recorded in the EU registry yet (finding R02).</param>
    [HttpGet("")]
    public async Task<IActionResult> Batteries([FromQuery] string? q, CancellationToken cancellationToken, [FromQuery] string? registry = null,
        [FromQuery] string? status = null, [FromQuery] string? cluster = null, [FromQuery] string? model = null, [FromQuery] int? page = null)
    {
        // One row per battery (redesign R5), and the waiting changes (round two, A2); then the filters and 50 a page (finding U10).
        var list = await pages.TeamListAsync(q, cancellationToken, onlyNotInTheRegistry: registry == "missing");
        return View(list with { Filtering = BatteryFilters.Apply(list.Rows, list.All, new BatteryPick(status, cluster, model, page), teamStatuses: true, showClusters: true, "Cluster") });
    }

    /// <summary>
    /// The EU's registration file for the published real batteries not recorded in the EU registry yet (R4a, never a test
    /// battery): one JSON file for up to 50, a zip with a file per 50 for more. The team uploads it on the EU's website;
    /// the app sends nothing. The team only.
    /// </summary>
    [HttpGet("registration-file")]
    public async Task<IActionResult> RegistrationFile([FromServices] TimeProvider clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var items = (await pages.RegistrationItemsAsync(cancellationToken)).Items;
        if (items.Count == 0)
        {
            TempData[ProductDataController.StatusKey] = EuRegistrationFile.NothingToRegister;
            return Redirect("/admin/batteries");
        }

        var day = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        Response.Headers.CacheControl = "private, no-store";
        return items.Count <= EuRegistrationFile.ItemsPerFile
            ? File(new System.Text.UTF8Encoding(false).GetBytes(EuRegistrationFile.Json(items)), "application/json; charset=utf-8", EuRegistrationFile.FileName(day))
            : File(EuRegistrationFile.Zip(items, day), "application/zip", EuRegistrationFile.ZipName(day));
    }

    /// <summary>The page to paste the dashboard's export of Registry IDs into (R4c). The team only.</summary>
    [HttpGet("registry-ids")]
    public IActionResult RegistryIds() =>
        View("RegistryIds", new RegistryIdsPage(pages.TodayText, string.Empty, null));

    /// <summary>
    /// Sets the Registry IDs of the pasted export (R4c) and shows what matched and what didn't. What can't be used changes
    /// nothing; the text stays in the box when no ID was set, so it can be put right and pasted again.
    /// </summary>
    [HttpPost("registry-ids")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RegistryIds([FromForm] string? pasted, [FromForm] string? registeredOn, CancellationToken cancellationToken)
    {
        var result = await pages.RecordRegistryIdsAsync(Who, pasted, registeredOn, cancellationToken);
        Response.Headers.CacheControl = "private, no-store";
        return View("RegistryIds", new RegistryIdsPage(registeredOn is { Length: > 0 } ? registeredOn.Trim() : pages.TodayText, result.Set > 0 ? string.Empty : pasted ?? string.Empty, result));
    }

    /// <summary>
    /// Finding R08: removes the passport of a battery marked for deletion (recycled or exported), with its earlier ones, once its ID is typed. Its addresses then
    /// answer that it no longer exists; one audit entry stays.
    /// </summary>
    [HttpPost("{packId}/remove-passport")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemovePassport(string packId, [FromForm] string? confirmId, [FromServices] PassportRemoval removal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(removal);
        var serial = (await pages.BatteryAsync(packId, cancellationToken: cancellationToken))?.SerialNumber ?? packId;
        if (await removal.RemoveAsync(ChangeSender.Team(Who), packId, confirmId, cancellationToken) is { } problem)
        {
            CardMessages.Put(TempData, packId, CardKey, "mark");
            CardMessages.Put(TempData, packId, CardErrorKey, $"Not removed: {problem}.");
            return Redirect(BatteryPages.BatteryHref(packId));
        }

        TempData[ProductDataController.StatusKey] = $"The passport of battery {serial} is removed. Its addresses now say it no longer exists; the audit log keeps who removed it and when.";
        return Redirect("/admin/batteries");
    }

    /// <summary>Records or corrects the battery's EU registry registration (finding R02).</summary>
    [HttpPost("{packId}/registry")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RecordRegistry(string packId, [FromForm] string? registeredOn, [FromForm] string? registrationId, CancellationToken cancellationToken)
    {
        var problem = await pages.RecordRegistryAsync(Who, packId, registeredOn, registrationId, cancellationToken);
        CardMessages.Put(TempData, packId, CardKey, "registry");
        CardMessages.Put(TempData, packId, CardStatusKey, problem is null ? "Saved: the EU registry record." : null);
        CardMessages.Put(TempData, packId, CardErrorKey, problem is null ? null : $"Not saved. {problem}");
        return Redirect($"{BatteryPages.BatteryHref(packId)}?section=registry");
    }

    /// <summary>
    /// "Check all passports now" (decision 65): the check of every published battery, with a plain result line. It runs
    /// on the app's stopping token, not the request's: a closed tab doesn't end a long run half way.
    /// </summary>
    [HttpPost("check")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CheckAll([FromServices] PublicationService publication, [FromServices] IHostApplicationLifetime lifetime)
    {
        ArgumentNullException.ThrowIfNull(lifetime);
        var result = await publication.ReconcileAsync(Who, lifetime.ApplicationStopping);
        TempData[ProductDataController.StatusKey] = result.Words;
        return Redirect("/admin/batteries");
    }

    [HttpGet("new")]
    public async Task<IActionResult> NewBattery([FromQuery] string? batch, CancellationToken cancellationToken) =>
        View(await pages.NewAsync(batchId: batch, cancellationToken: cancellationToken));

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(UploadService.MaxBytes + 65536)]
    public async Task<IActionResult> CreateBattery([FromForm] string? batchId, [FromForm] string? operatorId, [FromForm] string? clusterId, CancellationToken cancellationToken, IFormFile? export = null, [FromForm] string? softwareVersionId = null)
    {
        var form = Request.Form;
        string? Field(string name) => form.TryGetValue(name, out var value) ? value.ToString() : null;

        // R09: the battery system's export, when chosen, gives the battery its first readings; it must name this battery.
        byte[]? exportBytes = null;
        if (export is { Length: > 0 })
        {
            using var buffer = new MemoryStream();
            await export.CopyToAsync(buffer, cancellationToken);
            exportBytes = buffer.ToArray();
            if (uploads.NewBatteryFileProblem(exportBytes, Field("v.batterySerialNumber")) is { } fileProblem)
            {
                ViewData[ProductDataController.ErrorKey] = $"The battery wasn't created: {fileProblem}.";
                var typed = new EditorState(pages.ReadNew(Field), new EditorSave(EditorOutcome.Refused, [], []));
                return View("NewBattery", await pages.NewAsync(batchId, operatorId, clusterId, typed, cancellationToken, softwareVersionId));
            }
        }

        var (result, post) = await pages.CreateAsync(Who, batchId, operatorId, clusterId, Field, cancellationToken, softwareVersionId);
        if (result.Pack is { } pack)
        {
            TempData[ProductDataController.StatusKey] = "Draft battery created. Fill in what its passport still needs, then publish it.";
            if (exportBytes is not null)
            {
                var (done, problem) = await uploads.FillNewBatteryAsync(ChangeSender.Team(Who), pack.Id, Path.GetFileName(export!.FileName), exportBytes, cancellationToken);
                if (problem is null && done?.StartsWith(UploadPages.NothingSaved, StringComparison.Ordinal) == true)
                {
                    // Round two, E: every reading was refused, so the battery has none of them.
                    TempData[ProductDataController.StatusKey] = $"Draft battery created, but none of its export's readings were saved{done[UploadPages.NothingSaved.Length..]} Type its readings on its page.";
                }
                else if (problem is null)
                {
                    // Package T87: #87 is made from the export's extreme-temperature times, so nothing is left to type.
                    TempData[ProductDataController.StatusKey] = $"Draft battery created with its export's readings. {done}";
                }
                else
                {
                    TempData[ProductDataController.StatusKey] = null;
                    TempData[ProductDataController.ErrorKey] = $"Draft battery created, but its export's readings weren't saved: {problem}.";
                }
            }

            return Redirect(BatteryPages.BatteryHref(pack.Id));
        }

        var refused = result.Keys.Count(key => key.Outcome == KeyOutcome.Rejected);
        ViewData[ProductDataController.ErrorKey] = refused > 0
            ? $"The battery wasn't created: {Words.Count(refused, "value")} {(refused == 1 ? "was" : "were")} refused; {(refused == 1 ? "it's" : "they're")} marked below."
            : $"The battery wasn't created: {result.Problem?.TrimEnd('.')}.";
        var state = new EditorState(post, new EditorSave(EditorOutcome.Refused, result.Keys, []));
        return View("NewBattery", await pages.NewAsync(batchId, operatorId, clusterId, state, cancellationToken, softwareVersionId));
    }

    [HttpGet("{packId}")]
    public async Task<IActionResult> Battery(string packId, CancellationToken cancellationToken, [FromServices] Dpp.Identifiers.BatteryIdPool? pool = null)
    {
        var page = await WithUploadAsync(await pages.BatteryAsync(packId, cancellationToken: cancellationToken), cancellationToken);
        if (page is null)
        {
            return NotFound();
        }

        // A draft whose ID was picked may swap it for another available one (6d).
        if (pool is not null && await pool.OfAsync(packId, cancellationToken) is { Status: Dpp.Identifiers.ReleasedIdStatuses.Used } picked)
        {
            ViewData[SwapFromKey] = picked;
            ViewData[SwapIdsKey] = await pool.AvailableAsync(page.Sources.Model.Id, picked.IsDemo, cancellationToken);
        }

        return View(page);
    }

    /// <summary>The draft's released ID (6d), for "Change its battery ID…".</summary>
    public const string SwapFromKey = "SwapFrom";

    /// <summary>The IDs a draft may swap to: available, for its model or any.</summary>
    public const string SwapIdsKey = "SwapIds";

    [HttpPost("{packId}/battery-id")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SwapBatteryId(string packId, [FromForm] string? serialNumber, [FromServices] Dpp.Identifiers.BatteryIdPool pool, CancellationToken cancellationToken)
    {
        var problem = await pool.SwapAsync(Who, packId, serialNumber, cancellationToken);
        Card(packId, "mark", problem is null ? $"The battery now has serial number {serialNumber} and its battery ID; the old one is available again." : null, problem is null ? null : $"The battery ID didn't change: {problem}.");
        return Redirect(BatteryPages.BatteryHref(packId));
    }

    /// <summary>"Check the file" in the "Upload a file" section (decision 35, step 5c): the check shows in the section.</summary>
    [HttpPost("{packId}/upload")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(UploadService.MaxBytes + 65536)]
    [EnableRateLimiting(SecurityRateLimitPolicyNames.FileUpload)]
    public async Task<IActionResult> CheckUpload(string packId, IFormFile? file, CancellationToken cancellationToken)
    {
        var (checkId, problem) = await uploads.CheckAsync(ChangeSender.Team(Who), packId, file?.FileName, file?.OpenReadStream(), file?.Length ?? 0, cancellationToken);
        CardMessages.Put(TempData, packId, UploadPages.CheckKey, checkId);
        Card(packId, "upload", null, problem is null ? null : $"Not checked: {problem}.");
        return Redirect($"{BatteryPages.BatteryHref(packId)}?section=upload");
    }

    /// <summary>"Save" after the check (step 5c): the kept file goes through the save pipeline as the team.</summary>
    [HttpPost("{packId}/upload/save")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveUpload(string packId, [FromForm] string? checkId, CancellationToken cancellationToken)
    {
        var (done, uploadId, problem) = await uploads.SaveAsync(ChangeSender.Team(Who), packId, checkId, cancellationToken);
        CardMessages.Put(TempData, packId, UploadPages.OpenKey, uploadId);
        Card(packId, "upload", done, problem is null ? null : $"Not saved: {problem}.");
        return Redirect($"{BatteryPages.BatteryHref(packId)}?section=upload");
    }

    [HttpPost("{packId}")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> SaveValues(string packId, [FromForm] bool confirmed, CancellationToken cancellationToken) =>
        SaveAsync(packId, liveValues: false, confirmed, cancellationToken);

    [HttpPost("{packId}/live")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> SaveLiveValues(string packId, CancellationToken cancellationToken) =>
        SaveAsync(packId, liveValues: true, confirmed: true, cancellationToken);

    /// <summary>What the live values card says once the team has removed an old typed temperature (T87 review, 3).</summary>
    public const string OldTemperatureRemoved = "The old temperature reading was removed. #87 now shows the battery system's temperature histogram (E21), or stays empty until it arrives.";

    /// <summary>
    /// Removes a temperature typed in #87 before the export filled it (packages T87 and ET), for the team: a wrong old reading
    /// can be cleared, through the one save path, logged as any removal. Nothing can be written to #87.
    /// </summary>
    [HttpPost("{packId}/live/old-temperature")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveOldTemperature(string packId, [FromServices] SavePipeline pipeline, CancellationToken cancellationToken)
    {
        var result = await pipeline.SaveAsync(
            ChangeSender.Team(Who),
            new ChangeSet(TargetKind.Pack, packId, new Dictionary<string, System.Text.Json.Nodes.JsonNode?>(), "form", null, [Dpp.Catalog.AttributeCatalog.TemperatureInformation]),
            cancellationToken: cancellationToken);
        if (!result.Found)
        {
            return NotFound();
        }

        var key = result.Keys.FirstOrDefault();
        Card(
            packId,
            "live",
            key?.Outcome == KeyOutcome.Removed ? OldTemperatureRemoved : null,
            key?.Outcome == KeyOutcome.Removed ? null : $"The old temperature reading wasn't removed: {key?.Message ?? "there is none"}.");
        return Redirect(BatteryPages.BatteryHref(packId) + "#live");
    }

    [HttpPost("{packId}/cluster")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetCluster(string packId, [FromForm] string? clusterId, CancellationToken cancellationToken)
    {
        var problem = await pages.SetClusterAsync(Who, packId, clusterId, cancellationToken);
        Card(packId, "cluster", problem is null ? "Cluster changed. The passport didn't change: the cluster isn't passport data." : null, problem is null ? null : $"The cluster wasn't changed: {problem}.");
        return Redirect(BatteryPages.BatteryHref(packId));
    }

    /// <summary>A draft's "Change" for its batch (finding U17): another batch of its model.</summary>
    [HttpPost("{packId}/batch")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetBatch(string packId, [FromForm] string? batchId, CancellationToken cancellationToken)
    {
        var problem = await pages.SetBatchAsync(Who, packId, batchId, cancellationToken);
        Card(packId, "cluster", problem is null ? "Batch changed." : null, problem is null ? null : $"The batch wasn't changed: {problem}.");
        return Redirect(BatteryPages.BatteryHref(packId));
    }

    /// <summary>A draft's "Change" for its economic operator (finding U17).</summary>
    [HttpPost("{packId}/operator")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetOperator(string packId, [FromForm] string? operatorId, CancellationToken cancellationToken)
    {
        var problem = await pages.SetOperatorAsync(Who, packId, operatorId, cancellationToken);
        Card(packId, "cluster", problem is null ? "Economic operator changed." : null, problem is null ? null : $"The economic operator wasn't changed: {problem}.");
        return Redirect(BatteryPages.BatteryHref(packId));
    }

    /// <summary>The team cancels a hand-over waiting for the receiving cluster's answer (design 7.8, step 4d).</summary>
    [HttpPost("{packId}/handover/cancel")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelHandOver(string packId, [FromServices] HandOverService handOvers, CancellationToken cancellationToken)
    {
        var problem = await handOvers.CancelAsync(ChangeSender.Team(Who), packId, cancellationToken);
        Card(packId, "cluster", problem is null ? "Hand-over cancelled. The battery stays in its cluster." : null, problem is null ? null : $"Not cancelled: {problem}.");
        return Redirect(BatteryPages.BatteryHref(packId));
    }


    [HttpPost("{packId}/modules")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetModules(string packId, [FromForm] string? modules, CancellationToken cancellationToken)
    {
        var problem = await pages.SetModulesAsync(Who, packId, modules, cancellationToken);
        Card(packId, "module-list", problem is null ? "Modules saved. The passport didn't change: modules aren't passport data." : null, problem is null ? null : $"The modules weren't saved: {problem}.");
        return Redirect($"{BatteryPages.BatteryHref(packId)}#modules");
    }

    /// <summary>"Publish the waiting changes" (round three, 4): a change saved while the passport couldn't publish, now that nothing blocks it.</summary>
    [HttpPost("{packId}/publish-waiting")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> PublishWaiting(string packId, [FromServices] PublicationService publication, CancellationToken cancellationToken)
    {
        var outcome = await publication.PublishWaitingAsync(ChangeSender.Team(Who), packId, cancellationToken);
        if (outcome is null)
        {
            return NotFound();
        }

        Card(packId, "publication", outcome.Outcome == PublishOutcome.HeldBack ? null : PublishWords.For(outcome), outcome.Outcome == PublishOutcome.HeldBack ? PublishWords.For(outcome) : null);
        return Redirect(BatteryPages.BatteryHref(packId));
    }

    [HttpPost("{packId}/publish")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Publish(string packId, CancellationToken cancellationToken)
    {
        var result = await pages.PublishAsync(Who, packId, cancellationToken);
        if (result.Version is { } version && result.Problem is null)
        {
            Card(packId, "publication", result.Unchanged ? "Nothing new to publish: the passport is already up to date." : $"Version {version.Number} published.", null);
        }
        else
        {
            Card(packId, "publication", null, $"The passport wasn't published: {result.Problem}.");
        }

        return Redirect($"{BatteryPages.BatteryHref(packId)}#publication");
    }

    [HttpPost("{packId}/accidents")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(SecurityRateLimitPolicyNames.FileUpload)]
    public async Task<IActionResult> AddAccidentReport(string packId, IFormFile? file, [FromForm] string? title, [FromForm] string? language, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            Card(packId, "accidents", null, "Choose a file first.");
            return Redirect($"{BatteryPages.BatteryHref(packId)}#accidents");
        }

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, cancellationToken);
        var result = await documents.AddAccidentReportAsync(ChangeSender.Team(Who), packId, new DocumentUpload(file.FileName, buffer.ToArray(), title, language), cancellationToken);
        Card(packId, "accidents", result.Problem is null ? $"{result.Document!.FileName} added." : null, result.Problem is null ? null : $"The report wasn't added: {result.Problem}.");
        return Redirect($"{BatteryPages.BatteryHref(packId)}#accidents");
    }

    /// <summary>The team withdraws an accident report (S07): with its reason, after the page's confirm question.</summary>
    [HttpPost("{packId}/accidents/{documentId}/withdraw")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> WithdrawAccidentReport(string packId, string documentId, [FromForm] string? reason, CancellationToken cancellationToken)
    {
        var fileName = (await documents.AccidentReportsAsync(Reader.With(Who, ReaderRole.Team), packId, cancellationToken))?.FirstOrDefault(report => report.Id == documentId)?.FileName;
        var problem = await documents.WithdrawAccidentReportAsync(ChangeSender.Team(Who), packId, documentId, reason, cancellationToken);
        Card(packId, "accidents", problem is null ? $"{fileName} withdrawn." : null, problem is null ? null : $"The report wasn't withdrawn: {problem}.");
        return Redirect($"{BatteryPages.BatteryHref(packId)}#accidents");
    }

    /// <summary>The "Change status" window (design 7.4, step 4b): what happened and the re-stated values. "Repaired" is refused (decision 135).</summary>
    [HttpPost("{packId}/status")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangeStatus(string packId, [FromForm] string? what, CancellationToken cancellationToken)
    {
        var form = Request.Form;
        var before = (await pages.BatteryAsync(packId, cancellationToken: cancellationToken))?.Versions.Count ?? 0;
        if (await status.ChangeAsync(ChangeSender.Team(Who), packId, what, name => form.TryGetValue(name, out var value) ? value.ToString() : null, cancellationToken) is not { Found: true } result)
        {
            return NotFound();
        }

        var (done, problem) = status.Message(result, before);
        Card(packId, "status", done, problem);
        return Redirect($"{BatteryPages.BatteryHref(packId)}#status");
    }

    /// <summary>Scania places the battery on the market again (design 7.5): the team makes its new passport as a draft.</summary>
    [HttpPost("{packId}/successor")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MakeSuccessor(string packId, [FromForm] string? operatorId, CancellationToken cancellationToken)
    {
        var (done, problem, successorId) = await status.MakeSuccessorAsync(ChangeSender.Team(Who), packId, operatorId, cancellationToken);
        Card(packId, "status", done, problem);
        return Redirect($"{BatteryPages.BatteryHref(successorId ?? packId)}#status");
    }

    /// <summary>A new passport's draft is also made from another battery waiting for one (finding D17).</summary>
    [HttpPost("{packId}/successor/earlier")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddEarlier(string packId, [FromForm] string? earlierPackId, CancellationToken cancellationToken)
    {
        var (done, problem) = await status.AddEarlierAsync(ChangeSender.Team(Who), packId, earlierPackId, cancellationToken);
        Card(packId, "cluster", done, problem);
        return Redirect(BatteryPages.BatteryHref(packId));
    }

    /// <summary>Takes a battery off the new passport's draft (finding D17).</summary>
    [HttpPost("{packId}/successor/earlier/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveEarlier(string packId, [FromForm] string? earlierPackId, CancellationToken cancellationToken)
    {
        var (done, problem) = await status.RemoveEarlierAsync(ChangeSender.Team(Who), packId, earlierPackId, cancellationToken);
        Card(packId, "cluster", done, problem);
        return Redirect(BatteryPages.BatteryHref(packId));
    }

    /// <summary>Another operator places it on the market again (design 7.5): their details, or the link to their passport.</summary>
    [HttpPost("{packId}/successor/other")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> OtherOperator(string packId, [FromForm] string? operatorIdentifier, [FromForm] string? operatorInfo, [FromForm] string? passport, [FromForm] bool link, CancellationToken cancellationToken)
    {
        var (done, problem) = await status.OtherOperatorAsync(ChangeSender.Team(Who), packId, new OtherOperator(operatorIdentifier, operatorInfo, passport), link, cancellationToken);
        Card(packId, "status", done, problem);
        return Redirect($"{BatteryPages.BatteryHref(packId)}#status");
    }

    /// <summary>The team cancels the new passport while the old one isn't inactive (decision 34).</summary>
    [HttpPost("{packId}/successor/cancel")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelSuccessor(string packId, CancellationToken cancellationToken)
    {
        var (done, problem) = await status.CancelSuccessorAsync(ChangeSender.Team(Who), packId, cancellationToken);
        Card(packId, "status", done, problem);
        return Redirect($"{BatteryPages.BatteryHref(packId)}#status");
    }

    /// <summary>
    /// The team marks the passport invalid (design 7.7) or, for a waste battery, for deletion (design 7.6), with a reason,
    /// from the "Mark…" window that "More" opens (redesign R5, owner's item 2).
    /// </summary>
    [HttpPost("{packId}/mark")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Mark(string packId, [FromForm] string? what, [FromForm] string? reason, CancellationToken cancellationToken) =>
        what == "deletion"
            ? MarkResult(packId, await marks.MarkForDeletionAsync(ChangeSender.Team(Who), packId, reason, cancellationToken), "The passport is marked for deletion. It stays readable until it is deleted.")
            : MarkResult(packId, await marks.MarkInvalidAsync(ChangeSender.Team(Who), packId, reason, cancellationToken), "The passport is marked invalid. Every page says so; only the team undoes it.");

    /// <summary>The team undoes "invalid" or "marked for deletion" (J-8).</summary>
    [HttpPost("{packId}/mark/undo")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UndoMark(string packId, CancellationToken cancellationToken)
    {
        var (problem, published) = await marks.UndoWithOutcomeAsync(ChangeSender.Team(Who), packId, cancellationToken);
        return MarkResult(packId, problem, published is { Outcome: PublishOutcome.NewVersion or PublishOutcome.HeldBack }
            ? $"Undone: the passport is active again. {PublishWords.For(published)}" // round three, 4
            : "Undone: the passport is active again.");
    }

    private RedirectResult MarkResult(string packId, string? problem, string done)
    {
        // The message shows in the header, by the red line that says what the passport is (redesign R5).
        Card(packId, "mark", problem is null ? done : null, problem is null ? null : $"Nothing changed: {problem}.");
        return Redirect(BatteryPages.BatteryHref(packId));
    }

    [HttpPost("{packId}/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove(string packId, CancellationToken cancellationToken)
    {
        var (problem, serial) = await pages.RemoveDraftAsync(Who, packId, cancellationToken);
        if (problem is not null)
        {
            Card(packId, "remove", null, $"The battery wasn't removed: {problem}.");
            return Redirect($"{BatteryPages.BatteryHref(packId)}#remove");
        }

        TempData[ProductDataController.StatusKey] = $"Draft battery {serial} removed.";
        return Redirect("/admin/batteries");
    }

    private string Who => AccessControlService.CurrentEmail(User) is { Length: > 0 } email ? email : "admin";

    /// <summary>
    /// The page with its "Upload a file" section: the check kept by "Check the file" and the upload just saved. A page
    /// that takes no changes (a marked or earlier passport) gets none.
    /// </summary>
    /// <remarks>The battery's one-time messages move from TempData into ViewData here, on every path that shows the page.</remarks>
    private async Task<BatteryPage?> WithUploadAsync(BatteryPage? page, CancellationToken cancellationToken)
    {
        if (page is null)
        {
            return null;
        }

        CardMessages.Take(TempData, ViewData, page.Pack.Id);
        return page.Cards.FrozenAs is not null ? page : page with
        {
            Upload = await uploads.CardAsync(page.Pack, BatteryPages.BatteryHref(page.Pack.Id), forTeam: true, ViewData[UploadPages.CheckKey] as string, ViewData[UploadPages.OpenKey] as string, cancellationToken, viewer: Who),
        };
    }

    private void Card(string packId, string card, string? status, string? error)
    {
        CardMessages.Put(TempData, packId, CardKey, card);
        CardMessages.Put(TempData, packId, CardStatusKey, status);
        CardMessages.Put(TempData, packId, CardErrorKey, error);
    }

    /// <summary>
    /// Saves the battery's own values (the values card, which asks before publishing a new version) or its live values
    /// (in place, with the time they were measured). Refused values show the page again as typed.
    /// </summary>
    private async Task<IActionResult> SaveAsync(string packId, bool liveValues, bool confirmed, CancellationToken cancellationToken)
    {
        var form = Request.Form;
        var measured = liveValues ? MeasuredAt(form[MeasuredAtField].ToString(), form[MeasuredAtOffsetField].ToString()) : null;
        var saved = await pages.SaveAsync(
            Who,
            packId,
            liveValues,
            name => form.TryGetValue(name, out var value) ? value.ToString() : null,
            form[ProductDataController.StampField].ToString(),
            measured,
            confirmed,
            cancellationToken);
        if (saved is not { } result)
        {
            return NotFound();
        }

        var (post, save) = result;
        var anchor = liveValues ? "#live" : "#values";
        var done = (save.SavedCount, save.RemovedCount) switch
        {
            (> 0, > 0) => $"{Words.Count(save.SavedCount, "value")} saved and {save.RemovedCount} removed.",
            (> 0, _) => $"{Words.Count(save.SavedCount, "value")} saved.",
            (_, > 0) => $"{Words.Count(save.RemovedCount, "value")} removed.",
            _ => string.Empty,
        };
        var version = !liveValues && save.Outcomes.Count == 1 && save.Outcome is EditorOutcome.Saved or EditorOutcome.Refused
            ? " " + PublishWords.For(save.Outcomes[0].Outcome) // round two, A3
            : string.Empty;
        EditorState state = new(post, save);
        switch (save.Outcome)
        {
            case EditorOutcome.NotFound:
                return NotFound();
            case EditorOutcome.NeedsConfirmation:
                return View("Battery", await WithUploadAsync(await pages.BatteryAsync(packId, values: state, cancellationToken: cancellationToken), cancellationToken));
            case EditorOutcome.Refused:
                var refused = $"{done} {save.HistoryOnlyWords} {Words.Count(save.RefusedCount, "value")} not saved; {(save.RefusedCount == 1 ? "it's" : "they're")} marked below.{version}".TrimStart();
                if (liveValues)
                {
                    ViewData[CardKey] = "live";
                    ViewData[CardErrorKey] = refused;
                    return View("Battery", await WithUploadAsync(await pages.BatteryAsync(packId, live: state, cancellationToken: cancellationToken), cancellationToken));
                }

                ViewData[ProductDataController.EditorErrorKey] = refused;
                return View("Battery", await WithUploadAsync(await pages.BatteryAsync(packId, values: state, cancellationToken: cancellationToken), cancellationToken));
            case EditorOutcome.NothingChanged:
                if (liveValues)
                {
                    CardMessages.Put(TempData, packId, CardKey, "live");
                    CardMessages.Put(TempData, packId, CardInfoKey, "Nothing changed.");
                }
                else
                {
                    TempData[ProductDataController.EditorInfoKey] = "Nothing changed.";
                }

                return Redirect(BatteryPages.BatteryHref(packId) + anchor);
            default:
                if (liveValues)
                {
                    Card(packId, "live", save.LiveSavedWords(done), null); // round two, A3; older readings named (shared review)
                }
                else
                {
                    TempData[ProductDataController.EditorStatusKey] = $"{done}{version}";
                }

                return Redirect(BatteryPages.BatteryHref(packId) + anchor);
        }
    }

    /// <summary>A measurement time typed in a datetime-local input, read as UTC (no offset sent); null when blank or unreadable.</summary>
    public static DateTime? MeasuredAt(string? typed) => MeasuredAt(typed, null);

    /// <summary>
    /// A measurement time typed in the browser's time zone (a datetime-local input), as UTC (H1 round two): the page's script
    /// sends the browser's offset for that time in minutes east of UTC (<see cref="MeasuredAtOffsetField"/>). Without a
    /// readable offset the time is read as UTC, as the form says; the server's own zone is never used. Null when blank or
    /// unreadable.
    /// </summary>
    public static DateTime? MeasuredAt(string? typed, string? offsetMinutes)
    {
        if (string.IsNullOrWhiteSpace(typed)
            || !DateTime.TryParse(typed, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var local))
        {
            return null;
        }

        var offset = int.TryParse(offsetMinutes, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var minutes)
            && Math.Abs(minutes) <= MeasuredAtRule.MaxOffsetMinutes
                ? minutes
                : 0;
        return DateTime.SpecifyKind(DateTime.SpecifyKind(local, DateTimeKind.Unspecified).AddMinutes(-offset), DateTimeKind.Utc);
    }
}
