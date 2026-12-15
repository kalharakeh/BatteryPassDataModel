// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BatteryPassWeb.Controllers;

/// <summary>
/// The team's product data pages (design 12, decision 23): battery families with their models and batches, and the
/// manufacturing sites and economic operators. Passport values go through the save pipeline via <see cref="RecordEditor"/>.
/// </summary>
[Authorize(Policy = "AdminOnly")]
[Route("admin")]
public sealed class ProductDataController(ProductDataPages pages, RecordEditor editor, DppStore store, DocumentService documents) : Controller
{
    // Battery Pass code by Kassem Al-Harakeh - see LICENSE.
    public const string StatusKey = "StatusMessage";
    public const string ErrorKey = "ErrorMessage";

    /// <summary>Messages about an editor's own save or upload, shown in the editor's header card.</summary>
    public const string EditorStatusKey = "EditorStatusMessage";
    public const string EditorErrorKey = "EditorErrorMessage";

    /// <summary>The editor's anchor: after a save or upload the page opens at the editor, not at its top.</summary>
    public const string EditorAnchor = "#editor";

    /// <summary>Neutral information on the page or the editor ("Nothing changed."): neither a success nor a problem.</summary>
    public const string InfoKey = "InfoMessage";

    public const string EditorInfoKey = "EditorInfoMessage";

    /// <summary>The editor's hidden field with the stamp of what the page showed (RecordEditor.Stamp).</summary>
    public const string StampField = "shown";

    [HttpGet("families")]
    public async Task<IActionResult> Families(CancellationToken cancellationToken) =>
        View(await pages.FamiliesAsync(cancellationToken));

    [HttpPost("families")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateFamily([FromForm] string? name, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            TempData[ErrorKey] = "Give the new battery family a name.";
            return Redirect("/admin/families");
        }

        if (await pages.NameTakenAsync(RecordKind.Family, name, cancellationToken: cancellationToken) is { } taken)
        {
            TempData[ErrorKey] = $"The battery family wasn't added: {taken}.";
            return Redirect("/admin/families");
        }

        var familyId = await pages.CreateFamilyAsync(Who, name, cancellationToken);
        TempData[StatusKey] = "Battery family added. Add its first model below.";
        return Redirect(ProductDataPages.FamilyHref(familyId));
    }

    [HttpGet("families/{familyId}")]
    public async Task<IActionResult> Family(string familyId, [FromQuery] string? model, CancellationToken cancellationToken)
    {
        var page = await pages.FamilyAsync(familyId, model, cancellationToken: cancellationToken);
        return page is null ? NotFound() : View(page);
    }

    [HttpPost("families/{familyId}/name")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RenameFamily(string familyId, [FromForm] string? name, CancellationToken cancellationToken)
    {
        var family = await store.GetAsync<BatteryFamily>(familyId, cancellationToken);
        if (family is null)
        {
            return NotFound();
        }

        if (!string.IsNullOrWhiteSpace(name) && await pages.NameTakenAsync(RecordKind.Family, name, exceptId: familyId, cancellationToken: cancellationToken) is { } taken)
        {
            TempData[ErrorKey] = $"The name wasn't changed: {taken}.";
            return Redirect(FamilySection(familyId, null, FamilySections.Family));
        }

        if (await pages.RenameAsync<BatteryFamily>(Who, familyId, family.Name, name, cancellationToken))
        {
            TempData[StatusKey] = "Name saved.";
        }
        else
        {
            TempData[InfoKey] = "Nothing changed.";
        }

        return Redirect(FamilySection(familyId, null, FamilySections.Family));
    }

    [HttpPost("families/{familyId}/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveFamily(string familyId, CancellationToken cancellationToken)
    {
        var (removed, problem, name) = await pages.RemoveAsync(Who, RecordKind.Family, familyId, cancellationToken);
        if (!removed)
        {
            TempData[ErrorKey] = $"The battery family wasn't removed: {problem}";
            return Redirect(FamilySection(familyId, null, FamilySections.Family));
        }

        TempData[StatusKey] = $"Battery family {name} removed.";
        return Redirect("/admin/families");
    }

    /// <summary>Decision 66: a real copy of a demo family, with its models, batches, documents and the sites they use.</summary>
    [HttpPost("families/{familyId}/copy-as-real")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CopyFamilyAsReal(string familyId, [FromForm] string? name, CancellationToken cancellationToken)
    {
        if (await store.GetAsync<BatteryFamily>(familyId, cancellationToken) is not { } demo)
        {
            return NotFound();
        }

        // No request token: a copy runs to its end even if the page is closed, as "Reset demo data" does.
        var (copyId, problem) = await pages.CopyFamilyAsRealAsync(Who, familyId, name, CancellationToken.None);
        if (problem is not null)
        {
            TempData[ErrorKey] = CopyProblem(problem);
            return Redirect(FamilySection(familyId, null, FamilySections.Family));
        }

        TempData[StatusKey] = $"Real product data made: this family is a real copy of the demo family {demo.Name}, with its models, batches and documents. Real battery IDs can be used on its batches. The demo family is unchanged.";
        return Redirect(FamilySection(copyId!, null, FamilySections.Family));
    }

    [HttpPost("families/{familyId}/picture")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UploadFamilyPicture(string familyId, IFormFile? picture, CancellationToken cancellationToken)
    {
        if (picture is null || picture.Length == 0)
        {
            TempData[ErrorKey] = "Choose a PNG or JPEG picture first.";
            return Redirect(FamilySection(familyId, null, FamilySections.Family));
        }

        var problem = await pages.SetFamilyPictureAsync(Who, familyId, picture.FileName, await ReadAsync(picture, cancellationToken), cancellationToken);
        TempData[problem is null ? StatusKey : ErrorKey] = problem is null ? "Picture saved." : $"The picture was not saved: {problem}.";
        return Redirect(FamilySection(familyId, null, FamilySections.Family));
    }

    /// <summary>The family picture is shown on the public summary (decision 20), so anyone may load it.</summary>
    [AllowAnonymous]
    [HttpGet("~/dpp/families/{familyId}/picture")]
    public async Task<IActionResult> FamilyPicture(string familyId, CancellationToken cancellationToken)
    {
        var picture = await pages.FamilyPictureAsync(familyId, cancellationToken);
        return picture is { } found ? File(found.Content, found.ContentType) : NotFound();
    }

    /// <summary>A model's own picture, shown on its batteries' public summary instead of the family's (redesign R2).</summary>
    [HttpPost("models/{modelId}/picture")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UploadModelPicture(string modelId, IFormFile? picture, CancellationToken cancellationToken)
    {
        if (await store.GetAsync<BatteryModel>(modelId, cancellationToken) is not { } model)
        {
            return NotFound();
        }

        var problem = picture is null || picture.Length == 0
            ? "choose a PNG or JPEG picture first"
            : await pages.SetModelPictureAsync(Who, modelId, picture.FileName, await ReadAsync(picture, cancellationToken), cancellationToken);
        TempData[problem is null ? StatusKey : ErrorKey] = problem is null
            ? "Picture saved. Its batteries' public page shows it instead of the family's."
            : $"The picture was not saved: {problem}.";
        return Redirect(FamilySection(model.FamilyId, modelId, FamilySections.Modules));
    }

    [HttpPost("models/{modelId}/picture/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveModelPicture(string modelId, CancellationToken cancellationToken)
    {
        if (await store.GetAsync<BatteryModel>(modelId, cancellationToken) is not { } model)
        {
            return NotFound();
        }

        TempData[StatusKey] = await pages.RemoveModelPictureAsync(Who, modelId, cancellationToken)
            ? "Picture removed. Its batteries show the family's picture again."
            : "The model had no picture of its own.";
        return Redirect(FamilySection(model.FamilyId, modelId, FamilySections.Modules));
    }

    /// <summary>A model's picture is shown on the public summary like the family's, so anyone may load it.</summary>
    [AllowAnonymous]
    [HttpGet("~/dpp/models/{modelId}/picture")]
    public async Task<IActionResult> ModelPicture(string modelId, CancellationToken cancellationToken)
    {
        var picture = await pages.ModelPictureAsync(modelId, cancellationToken);
        return picture is { } found ? File(found.Content, found.ContentType) : NotFound();
    }

    [HttpPost("families/{familyId}/models")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateModel(string familyId, [FromForm] string? name, [FromForm] string? copyFrom, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            TempData[ErrorKey] = "Give the new battery model a name.";
            return Redirect(FamilySection(familyId, null, FamilySections.Models));
        }

        if (await pages.NameTakenAsync(RecordKind.Model, name, familyId, cancellationToken: cancellationToken) is { } taken)
        {
            TempData[ErrorKey] = $"The battery model wasn't added: {taken}.";
            return Redirect(FamilySection(familyId, null, FamilySections.Models));
        }

        var source = string.IsNullOrEmpty(copyFrom) ? null : await store.GetAsync<BatteryModel>(copyFrom, cancellationToken);
        var modelId = await pages.CreateModelAsync(Who, familyId, name, source?.Id, cancellationToken);
        if (modelId is null)
        {
            return NotFound();
        }

        TempData[EditorStatusKey] = source is null
            ? "Battery model added. Fill in its passport values below."
            : $"Battery model added with the values of {source.Name}. Check them and change what differs; uploaded documents weren't copied.";
        return Redirect(FamilySection(familyId, modelId, FamilySections.Values) + EditorAnchor);
    }

    [HttpPost("models/{modelId}/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveModel(string modelId, CancellationToken cancellationToken)
    {
        var model = await store.GetAsync<BatteryModel>(modelId, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        var (removed, problem, name) = await pages.RemoveAsync(Who, RecordKind.Model, modelId, cancellationToken);
        if (!removed)
        {
            TempData[EditorErrorKey] = $"The battery model wasn't removed: {problem}";
            return Redirect(FamilySection(model.FamilyId, modelId, FamilySections.Values) + EditorAnchor);
        }

        TempData[StatusKey] = $"Battery model {name} removed.";
        return Redirect(FamilySection(model.FamilyId, null, FamilySections.Models));
    }

    [HttpPost("models/{modelId}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveModel(string modelId, [FromForm] bool confirmed, CancellationToken cancellationToken)
    {
        var model = await store.GetAsync<BatteryModel>(modelId, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        return await SaveAsync<BatteryModel>(
            TargetKind.Model,
            modelId,
            model.Name,
            model.FamilyId,
            await pages.ModelEditorValuesAsync(model, cancellationToken), // with its version's Performance values while they are hidden (decision 127)
            confirmed,
            FamilySection(model.FamilyId, modelId, FamilySections.Values),
            async state =>
            {
                ViewData[FamilySections.SectionKey] = FamilySections.Values; // shown again at the values (decision 139)
                return View("Family", await pages.FamilyAsync(model.FamilyId, modelId, state, cancellationToken));
            },
            cancellationToken);
    }

    [HttpPost("models/{modelId}/module-description")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetModuleDescription(string modelId, [FromForm] string? description, CancellationToken cancellationToken)
    {
        var model = await store.GetAsync<BatteryModel>(modelId, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        if (await pages.SetModuleDescriptionAsync(Who, model, description, cancellationToken) is { } problem)
        {
            TempData[ErrorKey] = $"The module description wasn't saved: {problem}.";
        }
        else
        {
            TempData[StatusKey] = "Module description saved. The passport didn't change: it isn't passport data.";
        }

        return Redirect(FamilySection(model.FamilyId, modelId, FamilySections.Modules));
    }

    /// <summary>A serial number format that waits for the team's yes (decision 81): "modelId|format", how many batteries don't fit, and the first of them.</summary>
    public const string PendingSerialFormatKey = "PendingSerialFormat";
    public const string PendingSerialFormatMisfitsKey = "PendingSerialFormatMisfits";
    public const string PendingSerialFormatExamplesKey = "PendingSerialFormatExamples";

    /// <summary>A format that was refused, as typed, so the field still shows it.</summary>
    public const string TypedSerialFormatKey = "TypedSerialFormat";

    /// <summary>
    /// Sets or clears a model's serial number format (decision 81): app data, the team's only. A format that some of the
    /// model's batteries don't fit is saved only on the team's yes; the page says how many first.
    /// </summary>
    [HttpPost("models/{modelId}/serial-format")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetSerialFormat(string modelId, [FromForm] string? format, [FromForm] bool confirmed, [FromServices] BatteryPassWeb.Dpp.Identifiers.IIdentifierScheme identifiers, CancellationToken cancellationToken)
    {
        var model = await store.GetAsync<BatteryModel>(modelId, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        var save = await pages.SetSerialFormatAsync(Who, model, format, confirmed, identifiers, cancellationToken);
        if (save.Problem is { } problem)
        {
            TempData[ErrorKey] = $"The serial number format wasn't saved: {problem}.";
            TempData[TypedSerialFormatKey] = format;
        }
        else if (save.NeedsConfirmation)
        {
            TempData[PendingSerialFormatKey] = $"{modelId}|{save.Format}";
            TempData[PendingSerialFormatMisfitsKey] = save.Misfits;
            TempData[PendingSerialFormatExamplesKey] = string.Join(", ", save.Examples);
        }
        else if (!save.Changed)
        {
            TempData[InfoKey] = "Nothing changed.";
        }
        else if (save.Format is null)
        {
            TempData[StatusKey] = "Serial number format removed. This model takes any serial number again.";
        }
        else
        {
            var shared = save.SharedWith.Count == 0
                ? string.Empty
                : $" {(save.SharedWith.Count == 1 ? "Model" : "Models")} {string.Join(", ", save.SharedWith)} {(save.SharedWith.Count == 1 ? "has" : "have")} the same format.";
            TempData[StatusKey] = save.Labels.Count == 0
                ? $"Serial number format saved. A serial number that fits: {BatteryPassWeb.Dpp.Identifiers.SerialFormats.Example(save.Format)}.{shared} The passport didn't change: it isn't passport data."
                : $"Serial number format saved. A serial number that fits: {BatteryPassWeb.Dpp.Identifiers.SerialFormats.Example(save.Format)}.{shared} {string.Join(" ", save.Labels)}";
        }

        return Redirect(FamilySection(model.FamilyId, modelId, FamilySections.Modules));
    }

    /// <summary>A save of a model's answers that waits for the team's yes: "modelId|warranty=yes|cycling=no|…" and the count.</summary>
    public const string PendingAnswersKey = "PendingAnswers";
    public const string PendingAffectedKey = "PendingAnswersAffected";

    [HttpPost("models/{modelId}/questions")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetAnswers(string modelId, [FromForm] string? warranty, [FromForm] string? cycling, [FromForm] string? cadmiumOrLead, [FromForm] bool confirmed, CancellationToken cancellationToken)
    {
        var model = await store.GetAsync<BatteryModel>(modelId, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        static bool? Read(string? posted) => posted switch
        {
            "yes" => true,
            "no" => false,
            _ => null,
        };

        var posted = new ModelAnswers(Read(warranty), Read(cycling), Read(cadmiumOrLead));
        var save = await pages.SetModelAnswersAsync(Who, model, posted, confirmed, cancellationToken);
        if (save.NeedsConfirmation)
        {
            TempData[PendingAnswersKey] = $"{modelId}|warranty={warranty}|cycling={cycling}|cadmiumOrLead={cadmiumOrLead}";
            TempData[PendingAffectedKey] = save.Affected;
        }
        else if (!save.Saved)
        {
            TempData[InfoKey] = "Nothing changed.";
        }
        else
        {
            var answers = (await store.GetAsync<BatteryModel>(modelId, cancellationToken))!.Answers();
            TempData[StatusKey] = (answers.AllAnswered
                ? "Answers saved. The passport doesn't show them; they decide which values it needs."
                : "Answers saved. Answer all three before this model's batteries can be published.")
                + (save.Outcomes.Count > 0 ? " Changes that were waiting: " + PublishWords.ForMany(save.Outcomes) : string.Empty);
        }

        return Redirect(FamilySection(model.FamilyId, modelId, FamilySections.Questions));
    }

    [HttpPost("models/{modelId}/batches")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateBatch(string modelId, [FromForm] int? year, [FromForm] string? siteId, [FromForm] string? copyFrom, CancellationToken cancellationToken)
    {
        var model = await store.GetAsync<BatteryModel>(modelId, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        var added = await pages.AddBatchAsync(Who, modelId, year ?? 0, siteId ?? string.Empty, copyFrom, cancellationToken);
        if (added.Problem is not null)
        {
            TempData[ErrorKey] = $"The batch was not added: {added.Problem}.";
            return Redirect(FamilySection(model.FamilyId, modelId, FamilySections.Batches));
        }

        TempData[StatusKey] = added.CopiedFrom is null
            ? "Batch added."
            : $"Batch added with the values{(added.Documents > 0 ? " and documents" : string.Empty)} of {added.CopiedFrom}. Check them and change what differs.";
        return Redirect($"/admin/batches/{Uri.EscapeDataString(added.BatchId!)}");
    }

    [HttpPost("models/{modelId}/documents/{property}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UploadModelDocument(string modelId, string property, IFormFile? file, [FromForm] string? title, [FromForm] string? language, [FromForm] bool confirmed, CancellationToken cancellationToken)
    {
        var model = await store.GetAsync<BatteryModel>(modelId, cancellationToken);
        return model is null
            ? NotFound()
            : await UploadAsync(TargetKind.Model, modelId, property, file, title, language, confirmed, FamilySection(model.FamilyId, modelId, FamilySections.Values), cancellationToken);
    }

    /// <summary>"Add version" on the model page (package SV1): the first starts empty, a later one as a copy of the newest.</summary>
    [HttpPost("models/{modelId}/versions")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddSoftwareVersion(string modelId, [FromForm] string? number, CancellationToken cancellationToken)
    {
        var model = editor.SoftwareVersions.IsOff ? null : await store.GetAsync<BatteryModel>(modelId, cancellationToken); // hidden: decision 127
        if (model is null)
        {
            return NotFound();
        }

        var (_, problem) = await pages.AddSoftwareVersionAsync(Who, modelId, number, cancellationToken);
        TempData[problem is null ? StatusKey : ErrorKey] = problem is null
            ? $"Software version {number!.Trim()} added. Fill in or check its values on its page before a battery running it is published."
            : $"The software version wasn't added: {problem}.";
        return Redirect(FamilySection(model.FamilyId, modelId, FamilySections.Versions));
    }

    /// <summary>A software version's page (package SV1): its Performance and durability values, edited by the team.</summary>
    [HttpGet("versions/{versionId}")]
    public async Task<IActionResult> SoftwareVersion(string versionId, CancellationToken cancellationToken)
    {
        var page = editor.SoftwareVersions.IsOff ? null : await pages.SoftwareVersionAsync(versionId, cancellationToken: cancellationToken); // hidden: decision 127
        return page is null ? NotFound() : View(page);
    }

    [HttpPost("versions/{versionId}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSoftwareVersion(string versionId, [FromForm] bool confirmed, CancellationToken cancellationToken)
    {
        var version = editor.SoftwareVersions.IsOff ? null : await store.GetAsync<SoftwareVersion>(versionId, cancellationToken); // hidden: decision 127
        if (version is null)
        {
            return NotFound();
        }

        return await SaveAsync<SoftwareVersion>(
            TargetKind.Version,
            versionId,
            null,
            null,
            version.Values,
            confirmed,
            ProductDataPages.SoftwareVersionHref(versionId),
            async state => View("SoftwareVersion", await pages.SoftwareVersionAsync(versionId, state, cancellationToken)),
            cancellationToken);
    }

    [HttpPost("versions/{versionId}/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveSoftwareVersion(string versionId, CancellationToken cancellationToken)
    {
        var version = editor.SoftwareVersions.IsOff ? null : await store.GetAsync<SoftwareVersion>(versionId, cancellationToken); // hidden: decision 127
        var model = version is null ? null : await store.GetAsync<BatteryModel>(version.ModelId, cancellationToken);
        if (version is null || model is null)
        {
            return NotFound();
        }

        var (removed, problem, name) = await pages.RemoveAsync(Who, RecordKind.Version, versionId, cancellationToken);
        if (!removed)
        {
            TempData[EditorErrorKey] = $"The software version wasn't removed: {problem}";
            return Redirect(ProductDataPages.SoftwareVersionHref(versionId) + EditorAnchor);
        }

        TempData[StatusKey] = $"Software version {name} removed.";
        return Redirect(FamilySection(model.FamilyId, model.Id, FamilySections.Versions));
    }

    [HttpGet("batches/{batchId}")]
    public async Task<IActionResult> Batch(string batchId, CancellationToken cancellationToken)
    {
        var page = await pages.BatchAsync(batchId, cancellationToken: cancellationToken);
        return page is null ? NotFound() : View(page);
    }

    [HttpPost("batches/{batchId}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveBatch(string batchId, [FromForm] bool confirmed, CancellationToken cancellationToken)
    {
        var batch = await store.GetAsync<ProductionBatch>(batchId, cancellationToken);
        if (batch is null)
        {
            return NotFound();
        }

        return await SaveAsync<ProductionBatch>(
            TargetKind.Batch,
            batchId,
            null,
            null,
            batch.Values,
            confirmed,
            $"/admin/batches/{Uri.EscapeDataString(batchId)}",
            async state => View("Batch", await pages.BatchAsync(batchId, state, cancellationToken)),
            cancellationToken);
    }

    [HttpPost("batches/{batchId}/documents/{property}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UploadBatchDocument(string batchId, string property, IFormFile? file, [FromForm] string? title, [FromForm] string? language, [FromForm] bool confirmed, CancellationToken cancellationToken) =>
        await store.GetAsync<ProductionBatch>(batchId, cancellationToken) is null
            ? NotFound()
            : await UploadAsync(TargetKind.Batch, batchId, property, file, title, language, confirmed, $"/admin/batches/{Uri.EscapeDataString(batchId)}", cancellationToken);

    [HttpPost("batches/{batchId}/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveBatch(string batchId, CancellationToken cancellationToken)
    {
        var batch = await store.GetAsync<ProductionBatch>(batchId, cancellationToken);
        var model = batch is null ? null : await store.GetAsync<BatteryModel>(batch.ModelId, cancellationToken);
        if (batch is null || model is null)
        {
            return NotFound();
        }

        var (removed, problem, name) = await pages.RemoveAsync(Who, RecordKind.Batch, batchId, cancellationToken);
        if (!removed)
        {
            TempData[EditorErrorKey] = $"The batch wasn't removed: {problem}";
            return Redirect($"/admin/batches/{Uri.EscapeDataString(batchId)}{EditorAnchor}");
        }

        TempData[StatusKey] = $"{name} removed.";
        return Redirect(FamilySection(model.FamilyId, model.Id, FamilySections.Batches));
    }

    [HttpGet("sites-and-operators")]
    public async Task<IActionResult> SitesAndOperators([FromQuery] string? site, [FromQuery(Name = "operator")] string? economicOperator, CancellationToken cancellationToken) =>
        View(await pages.SitesAndOperatorsAsync(site, economicOperator, cancellationToken: cancellationToken));

    [HttpPost("sites")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateSite([FromForm] string? name, [FromForm] string? returnTo, CancellationToken cancellationToken)
    {
        var back = ProductDataPages.SafeReturn(returnTo);
        var listHref = back is null ? "/admin/sites-and-operators" : $"/admin/sites-and-operators?returnTo={Uri.EscapeDataString(back)}";
        if (string.IsNullOrWhiteSpace(name))
        {
            TempData[ErrorKey] = "Give the new manufacturing site a name.";
            return Redirect(listHref);
        }

        if (await pages.NameTakenAsync(RecordKind.Site, name, cancellationToken: cancellationToken) is { } taken)
        {
            TempData[ErrorKey] = $"The manufacturing site wasn't added: {taken}.";
            return Redirect(listHref);
        }

        var siteId = await pages.CreateSiteAsync(Who, name, cancellationToken);
        TempData[EditorStatusKey] = "Manufacturing site added. Fill in its passport values below.";
        return Redirect(ProductDataPages.SitesHref("site", siteId) + (back is null ? string.Empty : $"&returnTo={Uri.EscapeDataString(back)}") + EditorAnchor);
    }

    [HttpPost("sites/{siteId}/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveSite(string siteId, CancellationToken cancellationToken)
    {
        var (removed, problem, name) = await pages.RemoveAsync(Who, RecordKind.Site, siteId, cancellationToken);
        if (!removed)
        {
            TempData[EditorErrorKey] = $"The manufacturing site wasn't removed: {problem}";
            return Redirect(ProductDataPages.SitesHref("site", siteId) + EditorAnchor);
        }

        TempData[StatusKey] = $"Manufacturing site {name} removed.";
        return Redirect("/admin/sites-and-operators");
    }

    [HttpPost("sites/{siteId}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSite(string siteId, [FromForm] bool confirmed, CancellationToken cancellationToken)
    {
        var site = await store.GetAsync<ManufacturingSite>(siteId, cancellationToken);
        if (site is null)
        {
            return NotFound();
        }

        return await SaveAsync<ManufacturingSite>(
            TargetKind.Site,
            siteId,
            site.Name,
            null,
            site.Values,
            confirmed,
            ProductDataPages.SitesHref("site", siteId),
            async state => View("SitesAndOperators", await pages.SitesAndOperatorsAsync(siteId, null, state, cancellationToken)),
            cancellationToken);
    }

    /// <summary>Decision 66: a real copy of a demo manufacturing site, with its values and documents.</summary>
    [HttpPost("sites/{siteId}/copy-as-real")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CopySiteAsReal(string siteId, [FromForm] string? name, CancellationToken cancellationToken)
    {
        if (await store.GetAsync<ManufacturingSite>(siteId, cancellationToken) is null)
        {
            return NotFound();
        }

        var (copyId, problem) = await pages.CopySiteAsRealAsync(Who, siteId, name, CancellationToken.None);
        return CopiedAsReal("site", siteId, copyId, problem, "manufacturing site");
    }

    /// <summary>Decision 66: a real copy of a demo economic operator, with its values and documents.</summary>
    [HttpPost("operators/{operatorId}/copy-as-real")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CopyOperatorAsReal(string operatorId, [FromForm] string? name, CancellationToken cancellationToken)
    {
        if (await store.GetAsync<EconomicOperator>(operatorId, cancellationToken) is null)
        {
            return NotFound();
        }

        var (copyId, problem) = await pages.CopyOperatorAsRealAsync(Who, operatorId, name, CancellationToken.None);
        return CopiedAsReal("operator", operatorId, copyId, problem, "economic operator");
    }

    private static string CopyProblem(string problem) =>
        problem == ProductDataPages.CopyRunning ? "A copy is already running. Wait for it, then look again." : $"Nothing was copied: {problem}.";

    private RedirectResult CopiedAsReal(string kind, string demoId, string? copyId, string? problem, string kindWords)
    {
        if (problem is not null)
        {
            TempData[ErrorKey] = CopyProblem(problem);
            return Redirect(ProductDataPages.SitesHref(kind, demoId) + "#copy-as-real");
        }

        TempData[EditorStatusKey] = $"Real copy made: this {kindWords} is real product data with the demo one's values. The demo one is unchanged.";
        return Redirect(ProductDataPages.SitesHref(kind, copyId!) + EditorAnchor);
    }

    [HttpPost("operators")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateOperator([FromForm] string? name, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            TempData[ErrorKey] = "Give the new economic operator a name.";
            return Redirect("/admin/sites-and-operators");
        }

        if (await pages.NameTakenAsync(RecordKind.Operator, name, cancellationToken: cancellationToken) is { } taken)
        {
            TempData[ErrorKey] = $"The economic operator wasn't added: {taken}.";
            return Redirect("/admin/sites-and-operators");
        }

        var operatorId = await pages.CreateOperatorAsync(Who, name, cancellationToken);
        TempData[EditorStatusKey] = "Economic operator added. Fill in its passport values below.";
        return Redirect(ProductDataPages.SitesHref("operator", operatorId) + EditorAnchor);
    }

    [HttpPost("operators/{operatorId}/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveOperator(string operatorId, CancellationToken cancellationToken)
    {
        var (removed, problem, name) = await pages.RemoveAsync(Who, RecordKind.Operator, operatorId, cancellationToken);
        if (!removed)
        {
            TempData[EditorErrorKey] = $"The economic operator wasn't removed: {problem}";
            return Redirect(ProductDataPages.SitesHref("operator", operatorId) + EditorAnchor);
        }

        TempData[StatusKey] = $"Economic operator {name} removed.";
        return Redirect("/admin/sites-and-operators");
    }

    [HttpPost("operators/{operatorId}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveOperator(string operatorId, [FromForm] bool confirmed, CancellationToken cancellationToken)
    {
        var item = await store.GetAsync<EconomicOperator>(operatorId, cancellationToken);
        if (item is null)
        {
            return NotFound();
        }

        return await SaveAsync<EconomicOperator>(
            TargetKind.Operator,
            operatorId,
            item.Name,
            null,
            item.Values,
            confirmed,
            ProductDataPages.SitesHref("operator", operatorId),
            async state => View("SitesAndOperators", await pages.SitesAndOperatorsAsync(null, operatorId, state, cancellationToken)),
            cancellationToken);
    }

    /// <summary>A section of a family's page (decision 139): every form there returns to its own section, with its message.</summary>
    private static string FamilySection(string familyId, string? modelId, string section) => FamilySections.Href(familyId, modelId, section);

    private string Who => AccessControlService.CurrentEmail(User) is { Length: > 0 } email ? email : "admin";

    /// <summary>
    /// Saves an editor post: the record's name (when it has one) and its changed values. Refused values and the
    /// republish question show the page again with what was typed; anything else redirects back to it.
    /// </summary>
    private async Task<IActionResult> SaveAsync<T>(
        TargetKind kind,
        string id,
        string? currentName,
        string? familyId,
        IReadOnlyDictionary<string, AttributeValue> stored,
        bool confirmed,
        string pageHref,
        Func<EditorState, Task<IActionResult>> showAgain,
        CancellationToken cancellationToken)
        where T : class, IDppRecord
    {
        var form = Request.Form;
        var stamp = form[StampField].ToString();
        var post = editor.Read(editor.EditedAttributes(kind), stored, name => form.TryGetValue(name, out var value) ? RecordEditor.Posted(value) : null, stamp);
        var postedName = form["name"].ToString();
        string? nameTaken = null;
        var renamed = false;
        if (currentName is not null && !string.IsNullOrWhiteSpace(postedName) && RecordEditor.NameEdited(stamp, postedName))
        {
            var nameKind = kind switch { TargetKind.Model => RecordKind.Model, TargetKind.Site => RecordKind.Site, _ => RecordKind.Operator };
            nameTaken = await pages.NameTakenAsync(nameKind, postedName, familyId, id, cancellationToken);
            renamed = nameTaken is null && await pages.RenameAsync<T>(Who, id, currentName, postedName, cancellationToken);
        }

        var save = await editor.SaveAsync(ChangeSender.Team(Who), kind, id, post, confirmed, cancellationToken);
        var nameNote = nameTaken is null ? string.Empty : $" The name wasn't changed: {nameTaken}.";
        var notes = (renamed ? " Name saved." : string.Empty)
            + (save.Outcomes.Count > 0 && save.Outcome is EditorOutcome.Saved or EditorOutcome.Refused
                ? " " + PublishWords.ForMany(save.Outcomes) // round two, A3: per passport
                : string.Empty);
        var done = (save.SavedCount, save.RemovedCount) switch
        {
            (> 0, > 0) => $"{Words.Count(save.SavedCount, "value")} saved and {save.RemovedCount} removed.",
            (> 0, _) => $"{Words.Count(save.SavedCount, "value")} saved.",
            (_, > 0) => $"{Words.Count(save.RemovedCount, "value")} removed.",
            _ => string.Empty,
        };
        switch (save.Outcome)
        {
            case EditorOutcome.NotFound:
                return NotFound();
            case EditorOutcome.NeedsConfirmation:
                return await showAgain(new EditorState(post, save));
            case EditorOutcome.Refused:
                ViewData[EditorErrorKey] = $"{done} {Words.Count(save.RefusedCount, "value")} not saved; {(save.RefusedCount == 1 ? "it's" : "they're")} marked below.{notes}{nameNote}".TrimStart();
                return await showAgain(new EditorState(post, save));
            case EditorOutcome.NothingChanged:
                if (nameTaken is not null)
                {
                    TempData[EditorErrorKey] = nameNote.Trim();
                }
                else
                {
                    TempData[renamed ? EditorStatusKey : EditorInfoKey] = renamed ? "Name saved." : "Nothing changed.";
                }

                return Redirect(pageHref + EditorAnchor);
            default:
                TempData[EditorStatusKey] = $"{done}{notes}";
                if (nameTaken is not null)
                {
                    TempData[EditorErrorKey] = nameNote.Trim();
                }

                return Redirect(pageHref + EditorAnchor);
        }
    }

    private async Task<IActionResult> UploadAsync(TargetKind kind, string id, string property, IFormFile? file, string? title, string? language, bool confirmed, string pageHref, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            TempData[EditorErrorKey] = "Choose a file first.";
            return Redirect(pageHref + EditorAnchor);
        }

        // Like a typed change, an upload that publishes new versions of published passports is only made once confirmed (design 4.2).
        var published = await editor.AffectedAsync(kind, id, cancellationToken);
        if (published.Count > 0 && !confirmed)
        {
            TempData[EditorErrorKey] = $"The file was not uploaded: it would publish new versions of {Words.Count(published.Count, "passport")}. Tick \"Publish new versions\" next to the file, choose it again and upload.";
            return Redirect(pageHref + EditorAnchor);
        }

        var result = await documents.UploadAsync(ChangeSender.Team(Who), kind, id, property, new DocumentUpload(file.FileName, await ReadAsync(file, cancellationToken), title, language), cancellationToken);
        var outcomes = result.Problem is null ? await editor.OutcomesAsync(published, cancellationToken) : [];
        TempData[result.Problem is null ? EditorStatusKey : EditorErrorKey] = result.Problem is null
            ? $"{result.Document!.FileName} uploaded.{(outcomes.Count > 0 ? " " + PublishWords.ForMany(outcomes) : string.Empty)}"
            : $"The file was not uploaded: {result.Problem}.";
        return Redirect(pageHref + EditorAnchor);
    }

    private static async Task<byte[]> ReadAsync(IFormFile file, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, cancellationToken);
        return buffer.ToArray();
    }
}
