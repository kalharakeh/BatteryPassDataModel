// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Signing;
using BatteryPassWeb.Dpp.Store;

namespace BatteryPassWeb.Dpp.Publication;

/// <summary>A published passport as readers see it, with the version it comes from.</summary>
public sealed record PublishedPassport(PassportVersion Version, JsonObject Passport);

/// <summary>
/// Reads published passports (design 4.2): the active one per pack, or any version by its #5. Visibility filtering is
/// step 3's job; this returns the whole passport.
/// </summary>
public sealed class PassportReader(DppStore store, PassportSigner signer)
{
    // Battery Pass · Kassem Al-Harakeh
    /// <summary>The pack's current passport: the active version's signed core, its #2 and #4, and the live values.</summary>
    public async Task<PublishedPassport?> CurrentAsync(string packId, CancellationToken cancellationToken = default)
    {
        var version = await store.GetActiveVersionAsync(packId, cancellationToken);
        return version is null ? null : await ComposeAsync(version, cancellationToken);
    }

    /// <summary>
    /// The version with this passport ID (#5). An archived version comes without live values (they aren't versioned),
    /// so it lacks the required live set; that is expected and must not be "fixed" with today's live values.
    /// </summary>
    public async Task<PublishedPassport?> VersionAsync(string passportId, CancellationToken cancellationToken = default)
    {
        var version = await store.GetVersionByPassportIdAsync(passportId, cancellationToken);
        return version is null ? null : await ComposeAsync(version, cancellationToken);
    }

    /// <summary>
    /// Whether the version's signature holds (finding R23): the stored core is exactly what was signed at publication, and
    /// the key that signed it is one the app trusts. Otherwise the reason, in plain words.
    /// </summary>
    public SignatureCheck Check(PassportVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return signer.Check(version.StaticCore, version.Proof);
    }

    /// <summary>
    /// The version's public proof when it holds for the public data being served, else null (C3 round two, point 1). It is
    /// checked on every answer, against the data as it is cut now: when the who-sees-what list has changed since
    /// publication, the proof no longer matches and isn't served. A proof is served only when anyone can check it with the
    /// key from did.json: the key must be one the app trusts, and the proof must name the site's issuer and the key ID
    /// did.json lists for that key (C3 round three, point 2).
    /// </summary>
    public SignatureProof? PublicProof(PassportVersion version, JsonObject publicData)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(publicData);
        return version.Proof?.PublicView is { } proof
            && signer.Check(PublicPassport.SignedPart(publicData), proof).Holds
            && signer.Listed(proof)
            ? proof
            : null;
    }

    /// <summary>
    /// The version's proof over its EU public view (package R2, item 5) when it holds for the view being served, else
    /// null: the same rule as <see cref="PublicProof"/>, over <see cref="EuView.EuProof.SignedPart"/>. A version whose EU
    /// views weren't stored at publication has none (R2 round two, M2): its views are built on read.
    /// </summary>
    public SignatureProof? EuPublicProof(PassportVersion version, JsonObject euPublicView)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(euPublicView);
        return version.EuViews is not null && version.Proof?.EuPublicView is { } proof
            && signer.Check(EuView.EuProof.SignedPart(euPublicView), proof).Holds
            && signer.Listed(proof)
            ? proof
            : null;
    }

    private async Task<PublishedPassport> ComposeAsync(PassportVersion version, CancellationToken cancellationToken)
    {
        var liveValues = IsNewest(version.DppStatus)
            ? (await store.GetAsync<BatteryPack>(version.PackId, cancellationToken))?.Values
            : null;
        return new PublishedPassport(version, PassportStaticCore.Compose(version.StaticCore, version.DppStatus, version.LastUpdatedUtc, liveValues));
    }

    /// <summary>
    /// The battery's newest passport carries its live values: the active one, or one a mark has frozen (invalid, marked
    /// for deletion), which keeps the last values it had (redesign R6). An older version of the same passport (archived)
    /// and a passport a newer one replaced (inactive) have none.
    /// </summary>
    private static bool IsNewest(string status) =>
        status is DppStatuses.Active or DppStatuses.Invalid or DppStatuses.MarkedForDeletion;
}
