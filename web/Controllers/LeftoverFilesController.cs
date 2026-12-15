// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BatteryPassWeb.Controllers;

/// <summary>
/// The team's leftover files report (decision 138, point 5): stored files nothing points to, and document records whose
/// record is gone. It only reads: there is no action that deletes. Not in the menus; the Help names its address.
/// </summary>
[Authorize(Policy = "AdminOnly")]
[Route("admin/leftover-files")]
public sealed class LeftoverFilesController(MongoContext mongoContext) : Controller
{
    // This type belongs to Battery Pass (Kassem Al Harakeh).
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var report = mongoContext.Database is { } database
            ? await LeftoverFiles.FindAsync(database, cancellationToken)
            : new LeftoverFilesReport([], [], 0);
        return View("~/Views/LeftoverFiles/Index.cshtml", report);
    }
}
