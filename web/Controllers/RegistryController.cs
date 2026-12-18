// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BatteryPassWeb.Controllers;

/// <summary>
/// The Registry (decision 30): a read-only list of the published batteries a signed-in reader may open, searched like the
/// team's battery list, each opening its passport's detail page. A cluster admin answers the hand-overs waiting for them
/// at its top (step 4d). A customer admin has no Registry: their one list is Admin → Batteries (decision 124).
/// </summary>
[Authorize]
[Route("registry")]
public sealed class RegistryController(DppReaders readers, BatteryPages batteries) : Controller
{
    // Designed and written by Kassem Al-Harakeh.
    [HttpGet("")]
    public async Task<IActionResult> Index([FromQuery] string? q, [FromServices] HandOverService handOvers, CancellationToken cancellationToken, [FromServices] RestrictedReads? restricted = null,
        [FromQuery] string? status = null, [FromQuery] string? cluster = null, [FromQuery] string? model = null, [FromQuery] int? page = null)
    {
        // Decision 124: a customer admin's one battery list is Admin → Batteries; the search and filters go along.
        if (AccessControlService.IsCustomerAdmin(User))
        {
            return Redirect(ListPages.Href(AccessControlService.CustomerAdminBatteries, ("q", q), ("status", status), ("cluster", cluster), ("model", model), ("page", page?.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        }

        var reader = await readers.ForAsync(User, cancellationToken);
        var editor = await readers.EditorForAsync(User, cancellationToken);
        // One row per battery, the newest passport this reader may see (redesign R5, owner's item 3).
        // A cluster is the team's and its members' business: only they find batteries by it (redesign R6).
        var list = await batteries.ListOnePerBatteryAsync(q, row => RegistryList.MayList(reader, row), RegistryList.ShowsClusters(reader), cancellationToken);
        var registry = RegistryList.Build(reader, list, editor).Filtered(new BatteryPick(status, cluster, model, page)) with
        {
            Waiting = editor is null ? [] : await handOvers.WaitingForAsync(editor, cancellationToken),
        };

        // H1 round two: the list shows battery statuses (purchaser data) to restricted readers: the use notice, and one log
        // entry per reader and day. The team's own and a cluster admin's own batteries don't count.
        // The whole list counts, not only the page shown (finding U10).
        var othersStatuses = registry.Rows
            .Where(row => registry.BatteryStatusShown.Contains(row.PackId) && !RestrictedReads.IsOwnData(editor, row.ClusterId))
            .Select(row => row.PackId)
            .ToArray();
        if (restricted is not null && othersStatuses.Length > 0 && User.Identity?.IsAuthenticated == true)
        {
            var role = AccessControlService.DisplayRoleLabel(User);
            ViewData[RestrictedReads.RoleKey] = role;
            await restricted.NoteListAsync(ClusterRepository.NormalizeEmail(AccessControlService.CurrentEmail(User)), role, othersStatuses, cancellationToken);
        }

        return View(registry);
    }

    /// <summary>The receiving cluster's admin accepts or declines a hand-over (step 4d).</summary>
    [HttpPost("handovers/{handOverId}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Answer(string handOverId, [FromForm] bool accept, [FromServices] HandOverService handOvers, CancellationToken cancellationToken)
    {
        var editor = await readers.EditorForAsync(User, cancellationToken);
        var problem = editor is null ? HandOverService.NotTheReceiver : await handOvers.AnswerAsync(editor, handOverId, accept, cancellationToken);
        if (problem is null)
        {
            TempData[ProductDataController.StatusKey] = accept
                ? "Accepted. The battery is now yours; open its battery page from its row below."
                : "Declined. The battery stays with the sending customer.";
        }
        else
        {
            TempData[ProductDataController.ErrorKey] = $"{(accept ? "Not accepted" : "Not declined")}: {problem}.";
        }

        return Redirect(AccessControlService.BatteryListFor(User)); // a customer admin answers from Admin → Batteries (decision 124)
    }
}
