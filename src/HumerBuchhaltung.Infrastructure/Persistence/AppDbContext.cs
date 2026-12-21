using System.Reflection;
using System.Text.Json;
using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Backup;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>
/// Database context of the application: sign-in data (schema <c>auth</c>), Mandanten, who may
/// work in them, their master data and books (schema <c>core</c>) and the change log (schema <c>audit</c>).
/// </summary>
/// <remarks>
/// <para>
/// Data of a Mandant is only visible while that Mandant is open in the <see cref="MandantScope"/>
/// the context was created with. This holds for every query, without anyone having to remember it.
/// </para>
/// <para>
/// The Identity part of the model depends on the Identity options (schema version) that the
/// context finds through its application service provider. Inside the web application that is
/// the normal container. Everywhere else create the context with
/// <see cref="StandaloneAppDbContext.Create"/>, otherwise the model silently lacks the passkey table.
/// </para>
/// </remarks>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options, MandantScope scope)
    : IdentityUserContext<AppUser, Guid>(options)
{
    public const string ConnectionStringName = "Database";

    /// <summary>Name of the database trigger that refuses to change or delete entries of the change log.</summary>
    public const string AuditAppendOnlyTrigger = "Entries_AppendOnly";

    private const string AuthSchema = "auth";
    private const string CoreSchema = "core";
    private const string AuditSchema = "audit";
    private const string OpsSchema = "ops";

    public DbSet<Mandant> Mandanten => Set<Mandant>();

    public DbSet<MandantAccess> MandantAccess => Set<MandantAccess>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    // Read by the query filters below. EF Core evaluates them for each context instance,
    // so every request gets the limits of its own scope.
    private bool SeesAllMandanten => scope.IsUnrestricted;

    private Guid? OpenMandantId => scope.CurrentMandantId;

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Monetary amounts have the same precision everywhere.
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<AppUser>(user =>
        {
            user.ToTable("Users", AuthSchema);
            user.Property(u => u.DisplayName).HasMaxLength(AppUser.DisplayNameMaxLength);
            user.Property(u => u.SecondEmail).HasMaxLength(UserRules.EmailMaxLength);
        });
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("UserClaims", AuthSchema);
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("UserLogins", AuthSchema);
        builder.Entity<IdentityUserToken<Guid>>().ToTable("UserTokens", AuthSchema);

        // Only present from Identity schema version 3 on; see the remarks on this class.
        if (builder.Model.FindEntityType(typeof(IdentityUserPasskey<Guid>)) is not null)
        {
            builder.Entity<IdentityUserPasskey<Guid>>().ToTable("UserPasskeys", AuthSchema);
        }

        builder.Entity<Mandant>(mandant =>
        {
            mandant.ToTable("Mandanten", CoreSchema);
            mandant.Property(m => m.Id).ValueGeneratedNever();
            mandant.Property(m => m.Name).HasMaxLength(Mandant.NameMaxLength);
            mandant.Property(m => m.Type).HasConversion<string>().HasMaxLength(40);
        });

        // Not limited by the scope: this table is what the access check itself reads.
        builder.Entity<MandantAccess>(access =>
        {
            access.ToTable("MandantAccess", CoreSchema);
            access.HasKey(a => new { a.MandantId, a.UserId });
            access.HasIndex(a => a.UserId);
            access.HasOne<Mandant>().WithMany().HasForeignKey(a => a.MandantId).OnDelete(DeleteBehavior.Restrict);
            access.HasOne<AppUser>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<AuditEntry>(entry =>
        {
            entry.ToTable("Entries", AuditSchema, table => table.HasTrigger(AuditAppendOnlyTrigger));
            entry.Property(e => e.ActorKind).HasConversion<string>().HasMaxLength(20);
            entry.Property(e => e.ActorName).HasMaxLength(AuditEntry.NameMaxLength);
            entry.Property(e => e.EntityType).HasMaxLength(AuditEntry.EntityTypeMaxLength);
            entry.Property(e => e.EntityId).HasMaxLength(AuditEntry.EntityIdMaxLength);
            entry.Property(e => e.EntityLabel).HasMaxLength(AuditEntry.NameMaxLength);
            entry.Property(e => e.Action).HasConversion<string>().HasMaxLength(20);
            entry.Property(e => e.Changes).HasConversion(
                changes => JsonSerializer.Serialize(changes, JsonSerializerOptions.Web),
                json => JsonSerializer.Deserialize<List<AuditChange>>(json, JsonSerializerOptions.Web) ?? new List<AuditChange>(),
                new ValueComparer<IReadOnlyList<AuditChange>>(
                    (left, right) => ReferenceEquals(left, right),
                    changes => changes.Count,
                    changes => changes));
            entry.HasOne<Mandant>().WithMany().HasForeignKey(e => e.MandantId).OnDelete(DeleteBehavior.Restrict);
            entry.HasIndex(e => new { e.MandantId, e.Id });
            entry.HasIndex(e => new { e.IsAdministrative, e.Id });

            // Entries without a Mandant are read by the administration only, which asks for them explicitly.
            entry.HasQueryFilter(e => SeesAllMandanten || (e.MandantId != null && e.MandantId == OpenMandantId));
        });

        StammdatenModel.Configure(builder);
        BuchhaltungModel.Configure(builder);
        FahrtenModel.Configure(builder);
        EigenverbrauchModel.Configure(builder);
        UebernahmeModel.Configure(builder);
        RechnungenModel.Configure(builder);
        JahresabschlussModel.Configure(builder);
        AssistentModel.Configure(builder);
        SteuerwissenModel.Configure(builder);
        BankModel.Configure(builder);
        PruefungModel.Configure(builder);
        VeranlagungModel.Configure(builder);
        PostfachModel.Configure(builder);

        // Setting up and recording backups (schema "ops"). Belongs to no Mandant.
        builder.Entity<BackupKey>(key =>
        {
            key.ToTable("BackupKeys", OpsSchema);
            key.Property(k => k.Id).ValueGeneratedNever();
            key.Property(k => k.KeyId).HasMaxLength(64);
        });
        builder.Entity<BackupToken>(token =>
        {
            token.ToTable("BackupTokens", OpsSchema);
            token.Property(t => t.Id).ValueGeneratedNever();
            token.Property(t => t.Name).HasMaxLength(BackupToken.NameMaxLength);
            token.Property(t => t.TokenHash).HasMaxLength(64);
            token.HasIndex(t => t.TokenHash).IsUnique();
        });
        builder.Entity<BackupRun>(run =>
        {
            run.ToTable("BackupRuns", OpsSchema);
            run.Property(r => r.Id).ValueGeneratedNever();
            run.Property(r => r.SetName).HasMaxLength(BackupRun.SetNameMaxLength);
            run.Property(r => r.KeyId).HasMaxLength(64);
            run.Property(r => r.ClientVersion).HasMaxLength(BackupRun.ClientVersionMaxLength);
            run.HasIndex(r => r.CompletedAt);
        });

        foreach (var entityType in builder.Model.GetEntityTypes().Where(type => typeof(IMandantOwned).IsAssignableFrom(type.ClrType)).ToList())
        {
            LimitToOpenMandantMethod.MakeGenericMethod(entityType.ClrType).Invoke(this, [builder]);
        }
    }

    private static readonly MethodInfo LimitToOpenMandantMethod =
        typeof(AppDbContext).GetMethod(nameof(LimitToOpenMandant), BindingFlags.Instance | BindingFlags.NonPublic)!;

    private void LimitToOpenMandant<TEntity>(ModelBuilder builder)
        where TEntity : class, IMandantOwned =>
        builder.Entity<TEntity>().HasQueryFilter(entity => SeesAllMandanten || entity.MandantId == OpenMandantId);
}
