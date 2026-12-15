// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Documents;

namespace BatteryPassWeb.Services;

/// <summary>
/// The app's signing key and the name it signs under (finding R23, the owner's decision of 10 Nov 2026). The issuer is the
/// passport's own web address: <c>did:web:</c> and the host of the battery IDs' address (DPP_ID_BASE_URL). The key ID is
/// made from the key itself, so a new key gets a new ID. The keys the app trusts are its current key and the older
/// public keys listed in <see cref="TrustedKeysSetting"/>, so that passports signed before a key change still verify.
/// </summary>
public sealed class DemoSigningKeyService : IDisposable
{
    // Kassem Al-Harakeh, Battery Pass, 2026.
    /// <summary>The site's private signing key: base64 PKCS#8, P-256. Production doesn't start without it.</summary>
    public const string PrivateKeySetting = "BATTERY_PASS_SIGNING_PRIVATE_KEY_BASE64";

    /// <summary>Older public keys the app still trusts: base64 SubjectPublicKeyInfo (DER), separated by commas.</summary>
    public const string TrustedKeysSetting = "BATTERY_PASS_SIGNING_TRUSTED_PUBLIC_KEYS";

    /// <summary>Where the app publishes its keys for the issuer's name (the did:web rule for a name without a path).</summary>
    public const string DidDocumentPath = "/.well-known/did.json";

    /// <summary>The issuer when no address is set at all, as on a developer's PC.</summary>
    private const string LocalHost = "localhost";

    private readonly ECDsa _key;
    private readonly bool _ownsKey;

    /// <summary>The app's own key: BATTERY_PASS_SIGNING_PRIVATE_KEY_BASE64, else the local test key it makes for itself.</summary>
    public DemoSigningKeyService(string? idBaseUrl, string? appBaseUrl, string? trustedPublicKeys)
        : this(LoadOrCreateKey(), ownsKey: true, Host(idBaseUrl) ?? Host(appBaseUrl), trustedPublicKeys)
    {
    }

    /// <summary>A given key, for tests: the issuer comes from <paramref name="idBaseUrl"/>.</summary>
    public DemoSigningKeyService(ECDsa key, string? idBaseUrl = null, string? trustedPublicKeys = null)
        : this(key, ownsKey: false, Host(idBaseUrl), trustedPublicKeys)
    {
    }

    private DemoSigningKeyService(ECDsa key, bool ownsKey, string? host, string? trustedPublicKeys)
    {
        _key = key;
        _ownsKey = ownsKey;
        Issuer = $"did:web:{(host ?? LocalHost).Replace(":", "%3A", StringComparison.Ordinal)}";
        var own = key.ExportParameters(includePrivateParameters: false).Q;
        KeyId = Thumbprint(own);
        TrustedKeys = new[] { own }
            .Concat(ReadKeys(trustedPublicKeys).Where(key => key is not null).Select(key => key!.Value))
            .DistinctBy(Thumbprint)
            .ToArray();
    }

    /// <summary>The issuer's name: <c>did:web:www.sib-scania-eubp.eu</c> for https://www.sib-scania-eubp.eu.</summary>
    public string Issuer { get; }

    /// <summary>The key's JWK thumbprint (RFC 7638), base64url.</summary>
    public string KeyId { get; }

    public string VerificationMethod => $"{Issuer}#{KeyId}";

    /// <summary>The public points of the keys the app trusts: its own first, then the listed older ones.</summary>
    public IReadOnlyList<ECPoint> TrustedKeys { get; }

    /// <summary>True when the public point is one the app trusts.</summary>
    public bool Trusts(byte[] x, byte[] y) =>
        TrustedKeys.Any(key => key.X is not null && key.Y is not null && key.X.AsSpan().SequenceEqual(x) && key.Y.AsSpan().SequenceEqual(y));

    /// <summary>
    /// True when <paramref name="verificationMethod"/> is the key ID that <see cref="DidDocument"/> lists for this public
    /// point: the site's issuer, "#", the point's thumbprint, and the point one the app trusts (C3 round three, point 2).
    /// </summary>
    public bool Lists(string? verificationMethod, byte[] x, byte[] y) =>
        Trusts(x, y) && string.Equals(verificationMethod, $"{Issuer}#{Thumbprint(new ECPoint { X = x, Y = y })}", StringComparison.Ordinal);

    /// <summary>
    /// The issuer's DID document, served at <see cref="DidDocumentPath"/>: each trusted key as a JSON Web Key under the
    /// issuer's name, its ID made from the key. Public keys only.
    /// </summary>
    public JsonObject DidDocument()
    {
        var methods = new JsonArray();
        var assertions = new JsonArray();
        foreach (var key in TrustedKeys)
        {
            var id = $"{Issuer}#{Thumbprint(key)}";
            methods.Add(new JsonObject
            {
                ["id"] = id,
                ["type"] = "JsonWebKey2020",
                ["controller"] = Issuer,
                ["publicKeyJwk"] = new JsonObject
                {
                    ["kty"] = "EC",
                    ["crv"] = "P-256",
                    ["x"] = Base64Url.Encode(key.X!),
                    ["y"] = Base64Url.Encode(key.Y!),
                },
            });
            assertions.Add(id);
        }

        return new JsonObject
        {
            ["@context"] = new JsonArray("https://www.w3.org/ns/did/v1", "https://w3id.org/security/suites/jws-2020/v1"),
            ["id"] = Issuer,
            ["verificationMethod"] = methods,
            ["assertionMethod"] = assertions,
        };
    }

    /// <summary>The current key's public key as base64 SubjectPublicKeyInfo: what goes into the setting after a key change.</summary>
    public string PublicKeyText() => Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo());

    /// <summary>Why the trusted keys setting can't be read, or null. Names the entry by its place, never its text.</summary>
    public static string? UnreadableTrustedKeys(string? setting)
    {
        var keys = ReadKeys(setting);
        var bad = keys.Select((key, index) => (key, index)).Where(entry => entry.key is null).Select(entry => (entry.index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        return bad.Length == 0
            ? null
            : $"{TrustedKeysSetting} has an entry that isn't a P-256 public key (entry {string.Join(", ", bad)}). List each older public key as base64 SubjectPublicKeyInfo, separated by commas.";
    }

    /// <summary>
    /// Why Production can't start with this signing key setting, or null (the manager's decision 61). Without the setting
    /// the app would make a key on this machine and publish it as the site's key, so on a replaced server every earlier
    /// passport would show as not verified. Elsewhere always null: a developer's PC makes its own test key. The message
    /// never contains the setting's value.
    /// </summary>
    public static string? ProductionKeyProblem(bool production, string? setting)
    {
        if (!production)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(setting))
        {
            return $"{PrivateKeySetting} isn't set. In Production the site signs with its own key from this setting; without it the app would make a new key on this server, and passports signed before would show as not verified. Set it to the site's private key (base64 PKCS#8, P-256).";
        }

        try
        {
            using var key = ImportPrivateKey(Convert.FromBase64String(setting.Trim()));
            if (key.ExportParameters(includePrivateParameters: false).Curve.Oid.Value == ECCurve.NamedCurves.nistP256.Oid.Value)
            {
                return null;
            }
        }
        catch (Exception exception) when (exception is FormatException or CryptographicException)
        {
        }

        return $"{PrivateKeySetting} can't be read as a P-256 private key. Set it to the site's private key as base64 PKCS#8.";
    }

    /// <summary>
    /// The secret that encrypts the sign-in keys in the database (PL round two, point 1): 32 bytes made with HKDF from the
    /// private key's own number, never the key itself, so the same key gives the same secret however it was exported. Null
    /// when the setting is empty or can't be read; a developer's PC without the setting then keeps its sign-in keys
    /// unencrypted, and Production doesn't start without the setting.
    /// </summary>
    public static byte[]? DataProtectionSecret(string? setting)
    {
        if (string.IsNullOrWhiteSpace(setting))
        {
            return null;
        }

        try
        {
            using var key = ImportPrivateKey(Convert.FromBase64String(setting.Trim()));
            var privateNumber = key.ExportParameters(includePrivateParameters: true).D!;
            try
            {
                return HKDF.DeriveKey(
                    HashAlgorithmName.SHA256,
                    privateNumber,
                    32,
                    "BatteryPass sign-in keys v1"u8.ToArray(),
                    "encrypts dataProtectionKeys"u8.ToArray());
            }
            finally
            {
                CryptographicOperations.ZeroMemory(privateNumber);
            }
        }
        catch (Exception exception) when (exception is FormatException or CryptographicException)
        {
            return null;
        }
    }

    public byte[] SignData(byte[] data)
    {
        return _key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    public ECParameters ExportPublicParameters()
    {
        return _key.ExportParameters(includePrivateParameters: false);
    }

    public void Dispose()
    {
        if (_ownsKey)
        {
            _key.Dispose();
        }
    }

    /// <summary>The JWK thumbprint (RFC 7638) of a P-256 public point.</summary>
    private static string Thumbprint(ECPoint point) =>
        Base64Url.Encode(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{{\"crv\":\"P-256\",\"kty\":\"EC\",\"x\":\"{Base64Url.Encode(point.X!)}\",\"y\":\"{Base64Url.Encode(point.Y!)}\"}}")));

    /// <summary>
    /// The host (and a port other than the scheme's) of an address, lowercase and without a trailing dot, the same way the
    /// address check reads it; null when there is none.
    /// </summary>
    private static string? Host(string? address) =>
        DppLinks.WholeAddress(address) is { } uri
            ? uri.IsDefaultPort ? DppLinks.SiteHost(uri) : $"{DppLinks.SiteHost(uri)}:{uri.Port.ToString(CultureInfo.InvariantCulture)}"
            : null;

    /// <summary>Each entry of the setting as a P-256 public point, or null where an entry can't be read as one.</summary>
    private static IReadOnlyList<ECPoint?> ReadKeys(string? setting)
    {
        var entries = (setting ?? string.Empty).Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries);
        var keys = new List<ECPoint?>();
        foreach (var entry in entries)
        {
            try
            {
                using var key = ECDsa.Create();
                key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(entry), out var read);
                var parameters = key.ExportParameters(includePrivateParameters: false);
                keys.Add(read == Convert.FromBase64String(entry).Length && parameters.Curve.Oid.Value == ECCurve.NamedCurves.nistP256.Oid.Value
                    ? parameters.Q
                    : null);
            }
            catch (Exception exception) when (exception is FormatException or CryptographicException)
            {
                keys.Add(null);
            }
        }

        return keys;
    }

    private static ECDsa LoadOrCreateKey()
    {
        var configuredKey = Environment.GetEnvironmentVariable(PrivateKeySetting);
        if (!string.IsNullOrWhiteSpace(configuredKey))
        {
            return ImportPrivateKey(Convert.FromBase64String(configuredKey));
        }

        var keyPath = GetLocalKeyPath();
        if (File.Exists(keyPath))
        {
            return ImportPrivateKey(Convert.FromBase64String(File.ReadAllText(keyPath)));
        }

        Directory.CreateDirectory(Path.GetDirectoryName(keyPath)!);
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        File.WriteAllText(keyPath, Convert.ToBase64String(key.ExportPkcs8PrivateKey()));
        return key;
    }

    private static ECDsa ImportPrivateKey(byte[] pkcs8PrivateKey)
    {
        var key = ECDsa.Create();
        key.ImportPkcs8PrivateKey(pkcs8PrivateKey, out _);
        return key;
    }

    private static string GetLocalKeyPath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = AppContext.BaseDirectory;
        }

        return Path.Combine(localAppData, "BatteryPassDemo", "signing-key-p256.pkcs8");
    }
}
