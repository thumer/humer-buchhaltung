using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Plays the part of browser and authenticator (WebAuthn, ES256, attestation "none"), so that
/// tests go through the real passkey ceremonies: it answers the server's options with the JSON
/// a browser would send back.
/// </summary>
internal sealed class SoftwarePasskey : IDisposable
{
    private const byte UserPresent = 0x01;
    private const byte UserVerified = 0x04;
    private const byte AttestedCredentialData = 0x40;

    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly string _origin;
    private string? _userHandle;
    private uint _signCount;

    public SoftwarePasskey(string origin = ApiFactory.Origin) => _origin = origin;

    public byte[] CredentialId { get; } = RandomNumberGenerator.GetBytes(32);

    public string Id => Base64Url.EncodeToString(CredentialId);

    /// <summary>Whether the person unlocks the device (fingerprint, PIN). The server must insist on it.</summary>
    public bool VerifiesUser { get; init; } = true;

    private byte Flags => (byte)(UserPresent | (VerifiesUser ? UserVerified : 0));

    /// <summary>Answers <c>navigator.credentials.create()</c>: registers this passkey.</summary>
    public JsonElement Create(string creationOptionsJson)
    {
        using var options = JsonDocument.Parse(creationOptionsJson);
        var root = options.RootElement;
        var rpId = root.GetProperty("rp").GetProperty("id").GetString()!;
        _userHandle = root.GetProperty("user").GetProperty("id").GetString()!;
        var clientData = ClientData("webauthn.create", root.GetProperty("challenge").GetString()!);

        var publicKey = _key.ExportParameters(includePrivateParameters: false);
        byte[] coseKey =
        [
            0xA5,                       // map with five entries
            0x01, 0x02,                 // kty: EC2
            0x03, 0x26,                 // alg: ES256 (-7)
            0x20, 0x01,                 // crv: P-256
            0x21, 0x58, 0x20, .. publicKey.Q.X!,
            0x22, 0x58, 0x20, .. publicKey.Q.Y!,
        ];

        var credentialIdLength = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(credentialIdLength, (ushort)CredentialId.Length);
        byte[] authenticatorData =
        [
            .. AuthenticatorData(rpId, (byte)(Flags | AttestedCredentialData)),
            .. new byte[16],            // AAGUID: none
            .. credentialIdLength,
            .. CredentialId,
            .. coseKey,
        ];

        byte[] attestationObject =
        [
            0xA3,                       // map with three entries
            .. CborText("fmt"), .. CborText("none"),
            .. CborText("attStmt"), 0xA0,
            .. CborText("authData"), .. CborBytes(authenticatorData),
        ];

        return JsonSerializer.SerializeToElement(new
        {
            id = Id,
            rawId = Id,
            type = "public-key",
            authenticatorAttachment = "platform",
            clientExtensionResults = new { },
            response = new
            {
                clientDataJSON = Base64Url.EncodeToString(clientData),
                attestationObject = Base64Url.EncodeToString(attestationObject),
                transports = new[] { "internal" },
            },
        });
    }

    /// <summary>Answers <c>navigator.credentials.get()</c>: signs in with this passkey.</summary>
    public JsonElement Get(string requestOptionsJson)
    {
        using var options = JsonDocument.Parse(requestOptionsJson);
        var root = options.RootElement;
        var rpId = root.GetProperty("rpId").GetString()!;
        var clientData = ClientData("webauthn.get", root.GetProperty("challenge").GetString()!);
        var authenticatorData = AuthenticatorData(rpId, Flags);

        byte[] signed = [.. authenticatorData, .. SHA256.HashData(clientData)];
        var signature = _key.SignData(signed, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

        return JsonSerializer.SerializeToElement(new
        {
            id = Id,
            rawId = Id,
            type = "public-key",
            authenticatorAttachment = "platform",
            clientExtensionResults = new { },
            response = new
            {
                clientDataJSON = Base64Url.EncodeToString(clientData),
                authenticatorData = Base64Url.EncodeToString(authenticatorData),
                signature = Base64Url.EncodeToString(signature),
                userHandle = _userHandle,
            },
        });
    }

    public void Dispose() => _key.Dispose();

    private byte[] ClientData(string type, string challenge) =>
        JsonSerializer.SerializeToUtf8Bytes(new { type, challenge, origin = _origin, crossOrigin = false });

    private byte[] AuthenticatorData(string rpId, byte flags)
    {
        var counter = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(counter, ++_signCount);
        return [.. SHA256.HashData(Encoding.UTF8.GetBytes(rpId)), flags, .. counter];
    }

    private static byte[] CborText(string text) => [(byte)(0x60 | text.Length), .. Encoding.UTF8.GetBytes(text)];

    private static byte[] CborBytes(byte[] bytes) => bytes.Length switch
    {
        < 24 => [(byte)(0x40 | bytes.Length), .. bytes],
        < 256 => [0x58, (byte)bytes.Length, .. bytes],
        _ => [0x59, (byte)(bytes.Length >> 8), (byte)bytes.Length, .. bytes],
    };
}
