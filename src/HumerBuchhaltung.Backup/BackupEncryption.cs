using System.Buffers.Binary;
using System.Security.Cryptography;

namespace HumerBuchhaltung.Backup;

/// <summary>What <see cref="BackupEncryption.ScanAsync"/> found in an encrypted file without opening it.</summary>
public sealed record EncryptedFileInfo(string KeyId, long Frames, long CiphertextBytes);

/// <summary>The file is damaged, cut off, or was not encrypted for the given key.</summary>
public sealed class BackupFormatException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Encrypts a stream for one RSA public key, so that only the holder of the private key can
/// read it. The application encrypts before anything leaves it; the NAS stores ciphertext only
/// and never sees the private key.
/// </summary>
/// <remarks>
/// <para>
/// Layout of an encrypted file ("HBK1"):
/// <code>
/// "HBK1"                      4 bytes
/// key ID                      32 bytes  SHA-256 of the public key (SubjectPublicKeyInfo)
/// length of wrapped key       2 bytes   big endian
/// wrapped key                 n bytes   random 256-bit data key, RSA-OAEP with SHA-256
/// nonce prefix                4 bytes   random
/// frames, each:
///   kind                      1 byte    1 = more follow, 2 = last frame
///   length of ciphertext      4 bytes   big endian, at most 1 MiB
///   ciphertext                          AES-256-GCM
///   tag                       16 bytes
/// </code>
/// The nonce of a frame is the prefix followed by the frame number (8 bytes, big endian). The
/// header and the kind and number of the frame are authenticated with every frame. Frames can
/// therefore neither be reordered nor dropped, and a file that was cut off has no last frame.
/// </para>
/// <para>The data key is new for every file; a nonce is never used twice with the same key.</para>
/// </remarks>
public static class BackupEncryption
{
    /// <summary>Smaller keys are refused when a key is registered.</summary>
    public const int MinimumKeyBits = 3072;

    private const int FrameSize = 256 * 1024;
    private const int MaxFrameSize = 1024 * 1024;
    private const int TagSize = 16;
    private const int KeyIdSize = 32;
    private const int NoncePrefixSize = 4;
    private const byte More = 1;
    private const byte Last = 2;

    private static ReadOnlySpan<byte> Magic => "HBK1"u8;

    /// <summary>Identifies a key pair: the SHA-256 of the public key, as lowercase hex.</summary>
    public static string KeyId(RSA key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Convert.ToHexStringLower(SHA256.HashData(key.ExportSubjectPublicKeyInfo()));
    }

    /// <summary>Reads a public key in PEM form and checks that it is an RSA key of sufficient size.</summary>
    public static RSA ImportPublicKey(string pem)
    {
        var key = RSA.Create();
        try
        {
            key.ImportFromPem(pem);
        }
        catch (Exception exception) when (exception is ArgumentException or CryptographicException)
        {
            key.Dispose();
            throw new BackupFormatException("This is not an RSA public key in PEM form.", exception);
        }

        if (key.KeySize < MinimumKeyBits)
        {
            var bits = key.KeySize;
            key.Dispose();
            throw new BackupFormatException($"The key has {bits} bits; at least {MinimumKeyBits} are required.");
        }

        return key;
    }

    public static async Task EncryptAsync(Stream plaintext, Stream output, RSA publicKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(publicKey);

        var dataKey = RandomNumberGenerator.GetBytes(32);
        try
        {
            var wrapped = publicKey.Encrypt(dataKey, RSAEncryptionPadding.OaepSHA256);
            var header = new byte[Magic.Length + KeyIdSize + 2 + wrapped.Length + NoncePrefixSize];
            Magic.CopyTo(header);
            SHA256.HashData(publicKey.ExportSubjectPublicKeyInfo()).CopyTo(header, Magic.Length);
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(Magic.Length + KeyIdSize), (ushort)wrapped.Length);
            wrapped.CopyTo(header, Magic.Length + KeyIdSize + 2);
            RandomNumberGenerator.Fill(header.AsSpan(header.Length - NoncePrefixSize));
            await output.WriteAsync(header, cancellationToken);

            var headerHash = SHA256.HashData(header);
            var noncePrefix = header.AsMemory(header.Length - NoncePrefixSize);
            using var aes = new AesGcm(dataKey, TagSize);

            // One frame is read ahead, so that the last one can be marked as such.
            var current = new byte[FrameSize];
            var next = new byte[FrameSize];
            var currentLength = await plaintext.ReadAtLeastAsync(current, FrameSize, throwOnEndOfStream: false, cancellationToken);
            for (long number = 0; ; number++)
            {
                var nextLength = currentLength < FrameSize
                    ? 0
                    : await plaintext.ReadAtLeastAsync(next, FrameSize, throwOnEndOfStream: false, cancellationToken);
                var kind = currentLength < FrameSize || nextLength == 0 ? Last : More;

                var frame = new byte[5 + currentLength + TagSize];
                frame[0] = kind;
                BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(1), (uint)currentLength);
                aes.Encrypt(
                    Nonce(noncePrefix.Span, number),
                    current.AsSpan(0, currentLength),
                    frame.AsSpan(5, currentLength),
                    frame.AsSpan(5 + currentLength, TagSize),
                    AssociatedData(headerHash, kind, number));
                await output.WriteAsync(frame, cancellationToken);

                if (kind == Last)
                {
                    break;
                }

                (current, next) = (next, current);
                currentLength = nextLength;
            }

            await output.FlushAsync(cancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dataKey);
        }
    }

    /// <summary>Decrypts and checks a file. Throws <see cref="BackupFormatException"/> when it is damaged, cut off or meant for another key.</summary>
    public static async Task DecryptAsync(Stream input, Stream plaintext, RSA privateKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(plaintext);
        ArgumentNullException.ThrowIfNull(privateKey);

        var (header, wrapped) = await ReadHeaderAsync(input, cancellationToken);
        var keyId = Convert.ToHexStringLower(header.AsSpan(Magic.Length, KeyIdSize));
        if (keyId != KeyId(privateKey))
        {
            throw new BackupFormatException($"The file was encrypted for another key (key ID {keyId[..16]}…).");
        }

        byte[] dataKey;
        try
        {
            dataKey = privateKey.Decrypt(wrapped, RSAEncryptionPadding.OaepSHA256);
        }
        catch (CryptographicException exception)
        {
            throw new BackupFormatException("The key of the file could not be unwrapped with this private key.", exception);
        }

        try
        {
            var headerHash = SHA256.HashData(header);
            var noncePrefix = header.AsMemory(header.Length - NoncePrefixSize);
            using var aes = new AesGcm(dataKey, TagSize);
            await foreach (var (kind, number, body) in ReadFramesAsync(input, cancellationToken))
            {
                var length = body.Length - TagSize;
                var clear = new byte[length];
                try
                {
                    aes.Decrypt(
                        Nonce(noncePrefix.Span, number),
                        body.AsSpan(0, length),
                        body.AsSpan(length, TagSize),
                        clear,
                        AssociatedData(headerHash, kind, number));
                }
                catch (CryptographicException exception)
                {
                    throw new BackupFormatException($"Frame {number} is damaged or was changed.", exception);
                }

                await plaintext.WriteAsync(clear, cancellationToken);
            }

            await plaintext.FlushAsync(cancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dataKey);
        }
    }

    /// <summary>
    /// Checks without any key that a file is complete: a valid header, frames in order, a
    /// last frame and nothing after it. This is what the NAS can verify.
    /// </summary>
    public static async Task<EncryptedFileInfo> ScanAsync(Stream input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var (header, _) = await ReadHeaderAsync(input, cancellationToken);
        long frames = 0;
        long bytes = 0;
        await foreach (var (_, _, body) in ReadFramesAsync(input, cancellationToken))
        {
            frames++;
            bytes += body.Length - TagSize;
        }

        return new EncryptedFileInfo(Convert.ToHexStringLower(header.AsSpan(Magic.Length, KeyIdSize)), frames, bytes);
    }

    private static async Task<(byte[] Header, byte[] WrappedKey)> ReadHeaderAsync(Stream input, CancellationToken cancellationToken)
    {
        var start = new byte[Magic.Length + KeyIdSize + 2];
        await ReadExactlyAsync(input, start, "header", cancellationToken);
        if (!start.AsSpan(0, Magic.Length).SequenceEqual(Magic))
        {
            throw new BackupFormatException("This is not an encrypted backup file (wrong signature).");
        }

        var wrappedLength = BinaryPrimitives.ReadUInt16BigEndian(start.AsSpan(Magic.Length + KeyIdSize));
        if (wrappedLength is < 256 or > 2048)
        {
            throw new BackupFormatException("The header of the file is damaged.");
        }

        var rest = new byte[wrappedLength + NoncePrefixSize];
        await ReadExactlyAsync(input, rest, "header", cancellationToken);
        return ([.. start, .. rest], rest[..wrappedLength]);
    }

    private static async IAsyncEnumerable<(byte Kind, long Number, byte[] Body)> ReadFramesAsync(
        Stream input,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var prefix = new byte[5];
        for (long number = 0; ; number++)
        {
            await ReadExactlyAsync(input, prefix, $"frame {number}", cancellationToken);
            var kind = prefix[0];
            var length = BinaryPrimitives.ReadUInt32BigEndian(prefix.AsSpan(1));
            if (kind is not (More or Last) || length > MaxFrameSize)
            {
                throw new BackupFormatException($"Frame {number} is damaged.");
            }

            var body = new byte[length + TagSize];
            await ReadExactlyAsync(input, body, $"frame {number}", cancellationToken);
            yield return (kind, number, body);

            if (kind == Last)
            {
                if (await input.ReadAsync(new byte[1], cancellationToken) != 0)
                {
                    throw new BackupFormatException("There is data after the last frame.");
                }

                yield break;
            }
        }
    }

    private static async Task ReadExactlyAsync(Stream input, byte[] buffer, string what, CancellationToken cancellationToken)
    {
        var read = await input.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken);
        if (read != buffer.Length)
        {
            throw new BackupFormatException($"The file ends in the middle of the {what}; it was cut off.");
        }
    }

    private static byte[] Nonce(ReadOnlySpan<byte> prefix, long number)
    {
        var nonce = new byte[NoncePrefixSize + 8];
        prefix.CopyTo(nonce);
        BinaryPrimitives.WriteInt64BigEndian(nonce.AsSpan(NoncePrefixSize), number);
        return nonce;
    }

    private static byte[] AssociatedData(byte[] headerHash, byte kind, long number)
    {
        var data = new byte[headerHash.Length + 1 + 8];
        headerHash.CopyTo(data, 0);
        data[headerHash.Length] = kind;
        BinaryPrimitives.WriteInt64BigEndian(data.AsSpan(headerHash.Length + 1), number);
        return data;
    }
}
