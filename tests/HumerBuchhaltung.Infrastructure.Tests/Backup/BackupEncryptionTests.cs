using System.Security.Cryptography;
using HumerBuchhaltung.Backup;

namespace HumerBuchhaltung.Infrastructure.Tests.Backup;

/// <summary>
/// The encryption every backup goes through before it leaves the application: only the
/// private key opens it, and a file that was cut off or changed is noticed.
/// </summary>
[TestClass]
public sealed class BackupEncryptionTests
{
    private const int FrameSize = 256 * 1024;

    // Each frame: kind, length, ciphertext, tag.
    private const int FrameOverhead = 1 + 4 + 16;

    // Kept as text: a key object must not be shared by tests that run at the same time.
    private static string s_privateKey = null!;
    private static string s_publicKey = null!;
    private static string s_otherPrivateKey = null!;

    [ClassInitialize]
    public static void CreateKeys(TestContext context)
    {
        using var key = RSA.Create(BackupEncryption.MinimumKeyBits);
        using var otherKey = RSA.Create(BackupEncryption.MinimumKeyBits);
        s_privateKey = key.ExportPkcs8PrivateKeyPem();
        s_publicKey = key.ExportSubjectPublicKeyInfoPem();
        s_otherPrivateKey = otherKey.ExportPkcs8PrivateKeyPem();
    }

    private static RSA Key(string pem)
    {
        var key = RSA.Create();
        key.ImportFromPem(pem);
        return key;
    }

    private static async Task<byte[]> EncryptAsync(byte[] plain)
    {
        using var publicKey = BackupEncryption.ImportPublicKey(s_publicKey);
        using var output = new MemoryStream();
        await BackupEncryption.EncryptAsync(new MemoryStream(plain), output, publicKey, CancellationToken.None);
        return output.ToArray();
    }

    private static async Task<byte[]> DecryptAsync(byte[] encrypted, string? privateKeyPem = null)
    {
        using var key = Key(privateKeyPem ?? s_privateKey);
        using var output = new MemoryStream();
        await BackupEncryption.DecryptAsync(new MemoryStream(encrypted), output, key, CancellationToken.None);
        return output.ToArray();
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(1000)]
    [DataRow(FrameSize - 1)]
    [DataRow(FrameSize)]
    [DataRow(FrameSize + 1)]
    [DataRow((3 * FrameSize) + 17)]
    public async Task EncryptedData_ComesBackUnchanged(int length)
    {
        var plain = RandomNumberGenerator.GetBytes(length);

        var encrypted = await EncryptAsync(plain);
        var decrypted = await DecryptAsync(encrypted);

        CollectionAssert.AreEqual(plain, decrypted);
    }

    [TestMethod]
    public async Task EncryptedFile_ShowsNothingOfItsContent()
    {
        var plain = System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("Eingangsrechnung Musterfirma 1.234,56 EUR; ", 500)));

        var encrypted = await EncryptAsync(plain);
        var again = await EncryptAsync(plain);

        Assert.IsLessThan(0, encrypted.AsSpan().IndexOf("Musterfirma"u8), "Clear text in the encrypted file.");
        CollectionAssert.AreNotEqual(encrypted, again, "Every file gets a key of its own; the same content never looks the same twice.");
    }

    [TestMethod]
    public async Task Scan_RecognisesACompleteFile_WithoutAnyKey()
    {
        var plain = RandomNumberGenerator.GetBytes(FrameSize + 5);

        var info = await BackupEncryption.ScanAsync(new MemoryStream(await EncryptAsync(plain)), CancellationToken.None);

        using var key = Key(s_privateKey);
        Assert.AreEqual(BackupEncryption.KeyId(key), info.KeyId);
        Assert.AreEqual(2, info.Frames);
        Assert.AreEqual(plain.Length, info.CiphertextBytes);
    }

    [TestMethod]
    public async Task FileCutOff_IsNoticed_EvenExactlyBetweenTwoFrames()
    {
        var encrypted = await EncryptAsync(RandomNumberGenerator.GetBytes((2 * FrameSize) + 10));
        var lastFrame = 10 + FrameOverhead;
        int[] cuts = [0, 3, 40, 500, encrypted.Length - lastFrame - 7, encrypted.Length - lastFrame, encrypted.Length - 1];

        foreach (var cut in cuts)
        {
            var part = encrypted[..cut];

            await Assert.ThrowsExactlyAsync<BackupFormatException>(() => DecryptAsync(part), $"Decrypting a file cut at {cut} did not fail.");
            await Assert.ThrowsExactlyAsync<BackupFormatException>(
                () => BackupEncryption.ScanAsync(new MemoryStream(part), CancellationToken.None),
                $"A file cut at {cut} passed as complete.");
        }
    }

    [TestMethod]
    public async Task ChangedByte_IsNoticed_WhereverItIs()
    {
        var encrypted = await EncryptAsync(RandomNumberGenerator.GetBytes(5000));

        // In the signature, the key ID, the wrapped key, the nonce prefix, the content and the tag.
        foreach (var position in new[] { 1, 10, 100, 424, encrypted.Length - 2000, encrypted.Length - 3 })
        {
            var changed = (byte[])encrypted.Clone();
            changed[position] ^= 0x01;

            await Assert.ThrowsExactlyAsync<BackupFormatException>(() => DecryptAsync(changed), $"A change at byte {position} went unnoticed.");
        }
    }

    [TestMethod]
    public async Task FramesInAnotherOrder_AreNoticed()
    {
        var encrypted = await EncryptAsync(RandomNumberGenerator.GetBytes((2 * FrameSize) + 10));
        var frame = FrameSize + FrameOverhead;
        var header = encrypted.Length - (2 * frame) - (10 + FrameOverhead);
        byte[] swapped =
        [
            .. encrypted.AsSpan(0, header),
            .. encrypted.AsSpan(header + frame, frame),
            .. encrypted.AsSpan(header, frame),
            .. encrypted.AsSpan(header + (2 * frame)),
        ];

        await Assert.ThrowsExactlyAsync<BackupFormatException>(() => DecryptAsync(swapped));
    }

    [TestMethod]
    public async Task DataAfterTheEnd_IsNoticed()
    {
        byte[] extended = [.. await EncryptAsync(RandomNumberGenerator.GetBytes(100)), 0];

        await Assert.ThrowsExactlyAsync<BackupFormatException>(() => DecryptAsync(extended));
        await Assert.ThrowsExactlyAsync<BackupFormatException>(() => BackupEncryption.ScanAsync(new MemoryStream(extended), CancellationToken.None));
    }

    [TestMethod]
    public async Task AnotherPrivateKey_OpensNothing()
    {
        var encrypted = await EncryptAsync(RandomNumberGenerator.GetBytes(100));

        var exception = await Assert.ThrowsExactlyAsync<BackupFormatException>(() => DecryptAsync(encrypted, s_otherPrivateKey));

        Assert.Contains("another key", exception.Message);
    }

    [TestMethod]
    public void KeyBelowTheMinimumSize_IsRefused()
    {
        using var small = RSA.Create(2048);

        var exception = Assert.ThrowsExactly<BackupFormatException>(() => BackupEncryption.ImportPublicKey(small.ExportSubjectPublicKeyInfoPem()));

        Assert.Contains("2048 bits", exception.Message);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("kein Schlüssel")]
    [DataRow("-----BEGIN PUBLIC KEY-----\nAAAA\n-----END PUBLIC KEY-----")]
    public void SomethingThatIsNoKey_IsRefused(string pem) =>
        Assert.ThrowsExactly<BackupFormatException>(() => BackupEncryption.ImportPublicKey(pem));
}
