using HumerBuchhaltung.Domain.Jahresabschluss;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>The closed years of a Mandant (schema <c>core</c>): one row per Mandant and year, never changed or deleted.</summary>
internal static class JahresabschlussModel
{
    public const string TableName = "AbgeschlosseneJahre";

    public static void Configure(ModelBuilder builder) =>
        builder.Entity<AbgeschlossenesJahr>(entity =>
        {
            FahrtenModel.Table(entity, TableName);
            entity.Property(e => e.Notiz).HasMaxLength(Limits.Note);

            // A year is closed once; the second closing is refused by the database too.
            entity.HasIndex(e => new { e.MandantId, e.Jahr }).IsUnique();
        });
}
