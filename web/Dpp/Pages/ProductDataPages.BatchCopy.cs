// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Forms;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;

namespace BatteryPassWeb.Dpp.Pages;

/// <summary>What adding a batch did: its id, or the problem.</summary>
/// <param name="CopiedFrom">The earlier batch it started from, as the app names batches; null when it started empty.</param>
/// <param name="Documents">How many of that batch's documents came along.</param>
public sealed record AddedBatch(string? BatchId, string? Problem, string? CopiedFrom = null, int Documents = 0);

/// <summary>
/// A batch that starts from an earlier batch of the same model (decision 111): the values the team entered, and the
/// documents they link. The year, the site and the label (E8) are the new batch's own. Each document gets a record of the
/// new batch's own, so it is read by the new batch's rules and stays when the earlier batch is removed; the file itself
/// is the one already stored (package DD).
/// </summary>
public sealed partial class ProductDataPages
{
    // (Battery Pass; K. Al-Harakeh)
    public const string NotThisModelsBatch = "the batch to start from isn't one of this model's batches";

    public const string EarlierBatchChanged = "the earlier batch changed while it was copied, so nothing was added; try again";

    /// <summary>What a new batch takes over from an earlier one.</summary>
    private sealed record BatchStart(Dictionary<string, AttributeValue> Values, IReadOnlyList<DppDocument> Documents, List<string> ExampleDocumentIds);

    private async Task<BatchStart> StartFromAsync(ProductionBatch earlier, string batchId, string who, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var entered = new Dictionary<string, AttributeValue>(StringComparer.Ordinal);
        foreach (var attribute in RecordEditor.AttributesOf(TargetKind.Batch))
        {
            // The label is the new batch's own, and a value the schema allows only one way is already there.
            if (attribute.Property != AttributeCatalog.BatchNumber
                && editor.Forms.For(attribute).Kind != FormKind.Fixed
                && earlier.Values.TryGetValue(attribute.Property, out var value))
            {
                entered[attribute.Property] = new AttributeValue { Value = value.Value, GeneratedAtUtc = now, Source = "form", Who = who };
            }
        }

        // Only the files the values link: a file that was replaced stays with the earlier batch.
        var texts = entered.Values.Select(value => value.Value.ToJsonString()).ToArray();
        var linked = (await documents.ListOwnedAsync(TargetKind.Batch, earlier.Id, cancellationToken))
            .Where(document => texts.Any(text => text.Contains($"/dpp/documents/{Uri.EscapeDataString(document.Id)}\"", StringComparison.Ordinal)))
            .ToArray();
        var ids = linked.ToDictionary(document => document.Id, _ => $"doc-{Guid.NewGuid():N}", StringComparer.Ordinal);

        // A restricted document is only ever the batch's own file: a link to anything else is dead or another record's.
        foreach (var property in entered.Keys.Where(DppLinks.RestrictedDocumentProperties.Contains).ToArray())
        {
            if (DppLinks.DocumentIdOf(entered[property].Value) is not { } id || !ids.ContainsKey(id))
            {
                entered.Remove(property);
            }
        }

        // The demo's example files stay examples until the team replaces them (decision 70).
        bool IsExample(DppDocument document) => earlier.IsDemo || document.IsExample || earlier.ExampleDocumentIds.Contains(document.Id);
        var copies = linked.Select(document => new DppDocument
        {
            Id = ids[document.Id],
            OwnerKind = TargetKind.Batch,
            OwnerId = batchId,
            Property = document.Property,
            FileName = document.FileName,
            ContentType = document.ContentType,
            Length = document.Length,
            Sha256 = document.Sha256,
            FileId = document.FileId,
            Title = document.Title,
            Language = document.Language,
            UploadedAtUtc = document.UploadedAtUtc,
            UploadedBy = document.UploadedBy,
            IsExample = IsExample(document),
        }).ToArray();
        return new BatchStart(CopyValues(entered, ids, who, now), copies, copies.Where(copy => copy.IsExample).Select(copy => copy.Id).ToList());
    }

    /// <summary>The step a batch copy reports after each document record it stages (<see cref="CopyStepHook"/>).</summary>
    public const string BatchDocumentStep = "batch document";

    /// <summary>
    /// Stages the new batch's document records before the batch exists (decision 138, point 5): owned by its id, linked
    /// by nothing until the batch is stored, and on the files already stored. When one can't be made, or the copy stops,
    /// the records staged so far are removed again. False when the earlier batch's file went meanwhile.
    /// </summary>
    private async Task<bool> StageDocumentsAsync(string batchId, IReadOnlyList<DppDocument> copies)
    {
        var done = false;
        try
        {
            foreach (var copy in copies)
            {
                if (!await documents.InsertSharingFileAsync(copy, CancellationToken.None))
                {
                    return false;
                }

                await StepAsync(BatchDocumentStep);
            }

            done = true;
            return true;
        }
        finally
        {
            if (!done)
            {
                await documents.DeleteOwnedAsync(TargetKind.Batch, batchId, CancellationToken.None);
            }
        }
    }

    /// <summary>Removes the staged records of a batch that wasn't stored; their files stay while another record uses them.</summary>
    private async Task UnstageDocumentsAsync(string batchId, BatchStart? start)
    {
        if (start is { Documents.Count: > 0 })
        {
            await documents.DeleteOwnedAsync(TargetKind.Batch, batchId, CancellationToken.None);
        }
    }
}
