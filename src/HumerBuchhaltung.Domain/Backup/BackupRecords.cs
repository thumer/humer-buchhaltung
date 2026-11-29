namespace HumerBuchhaltung.Domain.Backup;

/// <summary>
/// The public key backups are encrypted for. The private key never reaches the application;
/// whoever holds it can read the backups. Replacing the key retires the old one; backups made
/// before still need the old private key.
/// </summary>
public sealed class BackupKey
{
    private BackupKey()
    {
    }

    public Guid Id { get; private set; }

    public string PublicKeyPem { get; private set; } = string.Empty;

    /// <summary>SHA-256 of the public key as hex; also stands at the start of every encrypted file.</summary>
    public string KeyId { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? RetiredAt { get; private set; }

    public static BackupKey Create(Guid id, string publicKeyPem, string keyId, DateTimeOffset now) =>
        new() { Id = id, PublicKeyPem = publicKeyPem, KeyId = keyId, CreatedAt = now };

    public void Retire(DateTimeOffset now) => RetiredAt ??= now;
}

/// <summary>
/// The credential of the device that fetches backups. Only a hash is stored; the token itself
/// is shown once when it is created. It opens nothing but the backup endpoints, and what they
/// hand out is encrypted.
/// </summary>
public sealed class BackupToken
{
    public const int NameMaxLength = 100;

    private BackupToken()
    {
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = string.Empty;

    /// <summary>SHA-256 of the token as hex.</summary>
    public string TokenHash { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? LastUsedAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public static BackupToken Create(Guid id, string name, string tokenHash, DateTimeOffset now) =>
        new() { Id = id, Name = name, TokenHash = tokenHash, CreatedAt = now };

    public void Used(DateTimeOffset now) => LastUsedAt = now;

    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;
}

/// <summary>One backup the fetching device reported as completely stored.</summary>
public sealed class BackupRun
{
    public const int SetNameMaxLength = 100;
    public const int ClientVersionMaxLength = 100;

    private BackupRun()
    {
    }

    public Guid Id { get; private set; }

    public Guid TokenId { get; private set; }

    public DateTimeOffset CompletedAt { get; private set; }

    /// <summary>Name of the backup set on the device, usually its timestamp.</summary>
    public string SetName { get; private set; } = string.Empty;

    public string KeyId { get; private set; } = string.Empty;

    public long DatabaseBytes { get; private set; }

    public int FileCount { get; private set; }

    public long FileBytes { get; private set; }

    public string ClientVersion { get; private set; } = string.Empty;

    public static BackupRun Record(
        Guid id,
        Guid tokenId,
        DateTimeOffset now,
        string setName,
        string keyId,
        long databaseBytes,
        int fileCount,
        long fileBytes,
        string clientVersion) =>
        new()
        {
            Id = id,
            TokenId = tokenId,
            CompletedAt = now,
            SetName = setName,
            KeyId = keyId,
            DatabaseBytes = databaseBytes,
            FileCount = fileCount,
            FileBytes = fileBytes,
            ClientVersion = clientVersion,
        };
}
