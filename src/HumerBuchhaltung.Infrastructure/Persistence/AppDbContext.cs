using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>
/// Database context of the application: sign-in data (schema <c>auth</c>) and,
/// from work package S0-7 on, the domain tables.
/// </summary>
/// <remarks>
/// The Identity part of the model depends on the Identity options (schema version) that the
/// context finds through its application service provider. Inside the web application that is
/// the normal container. Everywhere else create the context with
/// <see cref="StandaloneAppDbContext.Create"/>, otherwise the model silently lacks the passkey table.
/// </remarks>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityUserContext<AppUser, Guid>(options)
{
    public const string ConnectionStringName = "Database";

    private const string AuthSchema = "auth";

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
        });
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("UserClaims", AuthSchema);
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("UserLogins", AuthSchema);
        builder.Entity<IdentityUserToken<Guid>>().ToTable("UserTokens", AuthSchema);

        // Only present from Identity schema version 3 on; see the remarks on this class.
        if (builder.Model.FindEntityType(typeof(IdentityUserPasskey<Guid>)) is not null)
        {
            builder.Entity<IdentityUserPasskey<Guid>>().ToTable("UserPasskeys", AuthSchema);
        }
    }
}
