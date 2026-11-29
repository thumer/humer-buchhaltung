using System.Buffers.Text;
using System.Globalization;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HumerBuchhaltung.Infrastructure.Audit;

/// <summary>
/// Writes the change log. Whenever data is saved, one <see cref="AuditEntry"/> per changed
/// record is added to the same save, so that a change and its entry succeed or fail together.
/// </summary>
/// <remarks>
/// Every kind of record needs a rule in <see cref="Describe"/>: what it is called, which
/// Mandant it belongs to and which fields are recorded. A record without a rule makes the
/// save fail, so that nothing new can be stored unnoticed. Secrets (password hashes, keys,
/// tokens) are never recorded.
/// </remarks>
internal sealed class AuditInterceptor(IActorProvider actors, TimeProvider time) : SaveChangesInterceptor
{
    private const int ValueMaxLength = 500;

    // Technical side tables of the sign-in. What matters about them shows on the user:
    // "second factor enabled", "password changed".
    private static readonly HashSet<Type> Unrecorded =
    [
        typeof(IdentityUserToken<Guid>),
        typeof(IdentityUserClaim<Guid>),
        typeof(IdentityUserLogin<Guid>),
    ];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result) =>
        throw new NotSupportedException("Save asynchronously: the change log is written in SaveChangesAsync.");

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } context)
        {
            await RecordAsync(context, cancellationToken);
        }

        return result;
    }

    private async Task RecordAsync(DbContext context, CancellationToken cancellationToken)
    {
        var changed = context.ChangeTracker.Entries()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();

        if (changed.Any(entry => entry.Entity is AuditEntry && entry.State != EntityState.Added))
        {
            throw new InvalidOperationException("Entries of the change log are never changed or deleted.");
        }

        var names = await NameLookup.LoadAsync(context, changed, cancellationToken);
        var actor = actors.Current;
        var now = time.GetUtcNow();

        foreach (var entry in changed)
        {
            if (entry.Entity is AuditEntry || Unrecorded.Contains(entry.Metadata.ClrType))
            {
                continue;
            }

            var description = Describe(entry, names)
                ?? throw new InvalidOperationException(
                    $"No change-log rule for '{entry.Metadata.ClrType.Name}'. Add one to {nameof(AuditInterceptor)}.{nameof(Describe)}.");

            if (description.Changes.Count == 0)
            {
                continue;
            }

            context.Add(AuditEntry.Record(
                now,
                description.MandantId,
                description.IsAdministrative,
                actor.Kind,
                actor.Id,
                actor.Name,
                description.EntityType,
                description.EntityId,
                description.Label,
                entry.State switch
                {
                    EntityState.Added => AuditAction.Created,
                    EntityState.Deleted => AuditAction.Deleted,
                    _ => AuditAction.Changed,
                },
                description.Changes));
        }
    }

    private sealed record Description(
        string EntityType,
        string EntityId,
        string Label,
        Guid? MandantId,
        bool IsAdministrative,
        IReadOnlyList<AuditChange> Changes);

    /// <summary>The rule for each kind of record. Returns null for a kind nobody has thought about yet.</summary>
    private static Description? Describe(EntityEntry entry, NameLookup names) => entry.Entity switch
    {
        Mandant mandant => new Description(
            "Mandant",
            mandant.Id.ToString(),
            mandant.Name,
            mandant.Id,
            IsAdministrative: true,
            FieldChanges(entry, nameof(Mandant.Name), nameof(Mandant.Type))),

        MandantAccess access => new Description(
            "MandantAccess",
            $"{access.MandantId}/{access.UserId}",
            names.User(access.UserId),
            access.MandantId,
            IsAdministrative: true,
            PresenceChanges(entry, ("User", names.User(access.UserId)), ("Mandant", names.Mandant(access.MandantId)))),

        AppUser user => new Description(
            "User",
            user.Id.ToString(),
            user.DisplayName,
            MandantId: null,
            IsAdministrative: true,
            [
                .. FieldChanges(
                    entry,
                    nameof(AppUser.Email),
                    nameof(AppUser.DisplayName),
                    nameof(AppUser.IsAdmin),
                    nameof(AppUser.TwoFactorEnabled),
                    nameof(AppUser.LockoutEnd)),
                .. SecretChange(entry, nameof(AppUser.PasswordHash), "Password"),
            ]),

        // The signature counter changes with every sign-in; only adding and removing matters.
        IdentityUserPasskey<Guid> passkey => new Description(
            "UserPasskey",
            Shorten(Base64Url.EncodeToString(passkey.CredentialId), AuditEntry.EntityIdMaxLength),
            passkey.Data.Name ?? string.Empty,
            MandantId: null,
            IsAdministrative: true,
            entry.State == EntityState.Modified ? [] : PresenceChanges(entry, ("User", names.User(passkey.UserId)))),

        _ => null,
    };

    /// <summary>Before and after of the named fields, as far as they changed.</summary>
    private static List<AuditChange> FieldChanges(EntityEntry entry, params string[] fields)
    {
        var changes = new List<AuditChange>();
        foreach (var field in fields)
        {
            var property = entry.Property(field);
            var before = entry.State == EntityState.Added ? null : Format(property.OriginalValue);
            var after = entry.State == EntityState.Deleted ? null : Format(property.CurrentValue);

            // A new record lists what it starts with; "no" and "empty" are not worth a line.
            if (entry.State == EntityState.Added && property.CurrentValue is null or false)
            {
                continue;
            }

            if (before != after)
            {
                changes.Add(new AuditChange(field, before, after));
            }
        }

        return changes;
    }

    /// <summary>Records that a secret changed, never its value.</summary>
    private static List<AuditChange> SecretChange(EntityEntry entry, string field, string name)
    {
        var property = entry.Property(field);
        var changed = entry.State switch
        {
            EntityState.Added => property.CurrentValue is not null,
            EntityState.Modified => !Equals(property.OriginalValue, property.CurrentValue),
            _ => false,
        };
        return changed ? [new AuditChange(name, null, null)] : [];
    }

    /// <summary>For records that only exist or not: the given facts appear or disappear.</summary>
    private static List<AuditChange> PresenceChanges(EntityEntry entry, params (string Field, string Value)[] facts) =>
        entry.State switch
        {
            EntityState.Added => [.. facts.Select(fact => new AuditChange(fact.Field, null, fact.Value))],
            EntityState.Deleted => [.. facts.Select(fact => new AuditChange(fact.Field, fact.Value, null))],
            _ => [],
        };

    private static string? Format(object? value) => value switch
    {
        null => null,
        string text => Shorten(text, ValueMaxLength),
        bool flag => flag ? "true" : "false",
        DateTimeOffset moment => moment.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
        Enum member => member.ToString(),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => Shorten(value.ToString() ?? string.Empty, ValueMaxLength),
    };

    private static string Shorten(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    /// <summary>Names of the users and Mandanten that entries refer to, as they are at the time of the change.</summary>
    private sealed class NameLookup(Dictionary<Guid, string> users, Dictionary<Guid, string> mandanten)
    {
        public string User(Guid id) => users.GetValueOrDefault(id, id.ToString());

        public string Mandant(Guid id) => mandanten.GetValueOrDefault(id, id.ToString());

        public static async Task<NameLookup> LoadAsync(DbContext context, List<EntityEntry> changed, CancellationToken cancellationToken)
        {
            var userIds = new HashSet<Guid>();
            var mandantIds = new HashSet<Guid>();
            foreach (var entry in changed)
            {
                switch (entry.Entity)
                {
                    case MandantAccess access:
                        userIds.Add(access.UserId);
                        mandantIds.Add(access.MandantId);
                        break;
                    case IdentityUserPasskey<Guid> passkey when entry.State != EntityState.Modified:
                        userIds.Add(passkey.UserId);
                        break;
                }
            }

            // What is being saved right now wins over what the database still says.
            var users = context.ChangeTracker.Entries<AppUser>()
                .Where(entry => userIds.Contains(entry.Entity.Id))
                .ToDictionary(entry => entry.Entity.Id, entry => entry.Entity.DisplayName);
            var mandanten = context.ChangeTracker.Entries<Mandant>()
                .Where(entry => mandantIds.Contains(entry.Entity.Id))
                .ToDictionary(entry => entry.Entity.Id, entry => entry.Entity.Name);

            var missingUsers = userIds.Where(id => !users.ContainsKey(id)).ToList();
            if (missingUsers.Count > 0)
            {
                var loaded = await context.Set<AppUser>().AsNoTracking()
                    .Where(user => missingUsers.Contains(user.Id))
                    .Select(user => new { user.Id, user.DisplayName })
                    .ToListAsync(cancellationToken);
                loaded.ForEach(user => users[user.Id] = user.DisplayName);
            }

            var missingMandanten = mandantIds.Where(id => !mandanten.ContainsKey(id)).ToList();
            if (missingMandanten.Count > 0)
            {
                var loaded = await context.Set<Mandant>().AsNoTracking()
                    .Where(mandant => missingMandanten.Contains(mandant.Id))
                    .Select(mandant => new { mandant.Id, mandant.Name })
                    .ToListAsync(cancellationToken);
                loaded.ForEach(mandant => mandanten[mandant.Id] = mandant.Name);
            }

            return new NameLookup(users, mandanten);
        }
    }
}

/// <summary>Used where nobody is signed in: start-up tasks and requests without a session.</summary>
internal sealed class SystemActorProvider : IActorProvider
{
    public Actor Current => Actor.System;
}
