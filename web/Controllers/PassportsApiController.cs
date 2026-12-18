// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Api;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Publication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BatteryPassWeb.Controllers;

/// <summary>
/// The list of all passports, for the team only (design 5.2), on the new model (step 3c-1). Passports are created,
/// changed and published on the team's pages; the external API publishes for team tokens in 3c-2. Anyone may check a
/// published version's signature.
/// </summary>
[ApiController]
[Authorize(Policy = "AdminOnly")]
[Route("api/passports")]
public sealed class PassportsApiController(DppReaders readers, BatteryPages batteries, PassportApi api, PassportPages pages) : ControllerBase
{
    // Designed and written by Kassem Al-Harakeh.
    /// <summary>Every battery with its current passport, found by part of a passport ID, battery ID, serial number or cluster.</summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? q, CancellationToken cancellationToken)
    {
        var list = await batteries.ListAsync(q, cancellationToken);
        return Ok(new
        {
            query = list.Query,
            total = list.Total,
            passports = list.Rows.Select(row => new
            {
                batteryId = row.Identifier,
                serialNumber = row.SerialNumber,
                batteryFamily = row.FamilyName,
                batteryModel = row.ModelName,
                batch = row.BatchLabel,
                clusterId = row.ClusterId,
                passportId = (row.Active ?? row.Latest)?.DigitalProductPassportId,
                version = (row.Active ?? row.Latest)?.Number,
                dppStatus = row.StatusName,
            }).ToArray(),
        });
    }

    /// <summary>A published passport in full: the team sees every attribute.</summary>
    [HttpGet("{id}")]
    public async Task<IActionResult> Detail(string id, CancellationToken cancellationToken)
    {
        if (await PassportController.GoneAsync(this, id, json: true, cancellationToken) is { } gone)
        {
            return gone; // finding R08: asked before anything is looked up
        }

        var passport = await api.ReadAsync(await readers.ForAsync(User, cancellationToken), id, cancellationToken);
        if (passport is null)
        {
            return NotFound(new { error = DppApiController.NoPassport, id });
        }

        return Ok(new
        {
            batteryId = passport.Location.Identifier,
            passportId = passport.Version.DigitalProductPassportId,
            version = passport.Version.Number,
            dppStatus = passport.Version.DppStatus,
            signatureVerified = passport.SignatureVerified,
            signatureReason = passport.Signature.Reason,
            passport = passport.Passport,
        });
    }

    /// <summary>
    /// Whether a published version's stored core is still the one signed, with a key the site trusts, and the plain reason
    /// when it isn't. Its IDs and status are public data.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("{id}/verify")]
    public async Task<IActionResult> Verify(string id, CancellationToken cancellationToken)
    {
        if (await PassportController.GoneAsync(this, id, json: true, cancellationToken) is { } gone)
        {
            return gone; // finding R08: before the lookup, so a version left by a removal that stopped never answers
        }

        var version = await pages.FindAsync(id, cancellationToken);
        if (version is null)
        {
            return NotFound(new { error = DppApiController.NoPassport, id });
        }

        var signature = api.Signature(version);
        return Ok(new
        {
            passportId = version.DigitalProductPassportId,
            version = version.Number,
            dppStatus = version.DppStatus,
            signatureVerified = signature.Holds,
            signatureReason = signature.Reason,
        });
    }
}
