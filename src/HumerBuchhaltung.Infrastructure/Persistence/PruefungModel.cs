using HumerBuchhaltung.Domain.Pruefung;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>
/// Tables of the Prüflauf (schema <c>core</c>): the decisions „bewusst so“ and the last run of each scope. The hints themselves
/// are calculated anew on every run and never stored.
/// </summary>
/// <remarks>
/// One decision per hint and Mandant (its key), one last run per scope and Mandant. Neither refers to a record of the books by a
/// foreign key: a hint names its records in its key, and a decision outlives a Buchung that was taken back (the hint is gone then).
/// </remarks>
internal static class PruefungModel
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<Pruefentscheidung>(entity =>
        {
            FahrtenModel.Table(entity, "Pruefentscheidungen");
            entity.Property(e => e.Schluessel).HasMaxLength(Pruefhinweis.SchluesselMaxLength);
            entity.Property(e => e.Regel).HasMaxLength(Pruefentscheidung.RegelMaxLength);
            entity.Property(e => e.Begruendung).HasMaxLength(Pruefentscheidung.BegruendungMaxLength);
            entity.Property(e => e.Stand).HasMaxLength(Pruefentscheidung.StandLength);
            entity.Property(e => e.Version).IsConcurrencyToken();
            entity.HasIndex(e => new { e.MandantId, e.Schluessel }).IsUnique();
        });

        builder.Entity<Prueflauf>(entity =>
        {
            FahrtenModel.Table(entity, "Prueflaeufe");
            entity.Property(e => e.Umfang).HasMaxLength(Prueflauf.UmfangMaxLength);
            entity.Ignore(e => e.Zahlen);
            entity.HasIndex(e => new { e.MandantId, e.Umfang }).IsUnique();
        });

        // The last review by the language model of each scope; its conjectures as JSON, written and read by the application.
        builder.Entity<PruefDurchsicht>(entity =>
        {
            FahrtenModel.Table(entity, "PruefDurchsichten");
            entity.Property(e => e.Umfang).HasMaxLength(Prueflauf.UmfangMaxLength);
            entity.Property(e => e.DatenStand).HasMaxLength(PruefDurchsicht.DatenStandLength);
            entity.Property(e => e.Version).IsConcurrencyToken();
            entity.HasIndex(e => new { e.MandantId, e.Umfang }).IsUnique();
        });
    }
}
