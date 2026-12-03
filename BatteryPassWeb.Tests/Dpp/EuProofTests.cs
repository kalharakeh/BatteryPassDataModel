using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.EuView;
using BatteryPassWeb.Dpp.Signing;
using BatteryPassWeb.Dpp.Store;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Item 5 of package R2 (G08, G44): the EU's format has no place for a signature, so the EU public view is signed beside
/// it: at publication, with the app's existing key, the way the BatteryPass-Ready public part is. The proof covers the
/// view without the passport status and the last update, which change without a new version; it is served only while
/// it holds for the view as it is read now.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class EuProofTests(MongoFixture mongo)
{
    private static JsonObject EuPublic(PassportVersion version, PublicationRig rig, string status = DppStatuses.Active) =>
        EuViewMapper.Map(PublicPassport.Cut(PassportStaticCore.Compose(version.StaticCore, status, version.LastUpdatedUtc, null)), rig.Seed.Sources.Model.Answers()).Pub;

    [Fact]
    public async Task APublishedVersion_ShouldCarryAProofOverItsEuPublicView()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var version = (await rig.Store.GetActiveVersionAsync(rig.PackId))!;

        var proof = version.Proof!.EuPublicView;

        Assert.NotNull(proof);
        Assert.True(PassportSigner.Verify(EuProof.SignedPart(EuPublic(version, rig)), proof));
        Assert.Equal(PassportSigner.ProofType, proof.Type);
        Assert.Equal(version.Proof.Issuer, proof.Issuer);
        Assert.Equal(version.Proof.PublicKeyX, proof.PublicKeyX);
        Assert.NotEqual(version.Proof.PublicView!.Hash, proof.Hash);
    }

    [Fact]
    public async Task TheProof_ShouldBeServed_WhileItHolds_WhateverTheStatusAndTheLastUpdate()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var version = (await rig.Store.GetActiveVersionAsync(rig.PackId))!;
        var reader = SigningTesting.Passports(rig.Store);

        Assert.NotNull(reader.EuPublicProof(version, EuPublic(version, rig)));
        var marked = EuPublic(version, rig, DppStatuses.Invalid);
        marked["lastUpdate"] = "2031-01-01T00:00:00Z";
        Assert.NotNull(reader.EuPublicProof(version, marked));
    }

    [Fact]
    public async Task TheProof_ShouldNotBeServed_ForAViewItDoesntCover()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var version = (await rig.Store.GetActiveVersionAsync(rig.PackId))!;
        var reader = SigningTesting.Passports(rig.Store);
        var changed = EuPublic(version, rig);
        changed["manufacturingDate"] = "1999-01";

        Assert.Null(reader.EuPublicProof(version, changed));
    }

    /// <summary>A version published before the EU proof existed has none, and nothing pretends otherwise.</summary>
    [Fact]
    public async Task AnOlderVersion_ShouldHaveNoEuProof()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var version = (await rig.Store.GetActiveVersionAsync(rig.PackId))!;
        var older = new PassportVersion
        {
            Id = version.Id,
            PackId = version.PackId,
            Number = version.Number,
            DigitalProductPassportId = version.DigitalProductPassportId,
            DppStatus = version.DppStatus,
            PublishedAtUtc = version.PublishedAtUtc,
            LastUpdatedUtc = version.LastUpdatedUtc,
            PublishedBy = version.PublishedBy,
            StaticCore = version.StaticCore,
            Proof = new PassportSigner(SigningTesting.Keys).Sign(version.StaticCore, version.PublishedAtUtc),
        };

        Assert.Null(older.Proof!.EuPublicView);
        Assert.Null(SigningTesting.Passports(rig.Store).EuPublicProof(older, EuPublic(older, rig)));
    }

    [Fact]
    public void TheSignedPart_ShouldLeaveOutTheStatusAndTheLastUpdateOnly()
    {
        var pub = EuViewMapper.Map(EuViewMapperTests.SeedPassport(), DppTestSeed.Answers).Pub;

        var part = EuProof.SignedPart(pub);

        Assert.Null(part["dppStatus"]);
        Assert.Null(part["lastUpdate"]);
        Assert.Equal(pub.Count - 2, part.Count);
        Assert.NotNull(pub["dppStatus"]);
    }
}
