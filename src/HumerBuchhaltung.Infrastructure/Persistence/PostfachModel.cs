using HumerBuchhaltung.Domain.Postfach;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>
/// Tables of the Postfachimport: the connected mailboxes (schema <c>ops</c>, they belong to no Mandant) and, per Mandant
/// (schema <c>core</c>), its folders, the mails fetched from them and what became of each attachment.
/// </summary>
/// <remarks>
/// No token is stored here. Mails and attachments refer to their folder and mail by the pair (MandantId, Id), so the
/// database refuses a mail in a folder of another Mandant. An attachment names its Beleg without a reference the database
/// enforces: the Beleg can be deleted for good or moved to another Mandant, the record of the fetch stays.
/// </remarks>
internal static class PostfachModel
{
    private const string OpsSchema = "ops";
    private const int EnumLength = 40;

    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<PostfachVerbindung>(entity =>
        {
            entity.ToTable("PostfachVerbindungen", OpsSchema);
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Anbieter).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.KontoKennung).HasMaxLength(PostfachVerbindung.KontoKennungMaxLength);
            entity.Property(e => e.Konto).HasMaxLength(PostfachVerbindung.KontoMaxLength);
            entity.Property(e => e.Stand).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.LetzterFehler).HasMaxLength(PostfachVerbindung.FehlerMaxLength);
            entity.Ignore(e => e.IstVerbunden);

            // One row per account: connecting it again continues the row and its folders.
            entity.HasIndex(e => new { e.Anbieter, e.KontoKennung }).IsUnique();
        });

        builder.Entity<PostfachOrdner>(entity =>
        {
            FahrtenModel.Table(entity, "PostfachOrdner");
            entity.Property(e => e.OrdnerKennung).HasMaxLength(PostfachOrdner.OrdnerKennungMaxLength);
            entity.Property(e => e.Pfad).HasMaxLength(PostfachOrdner.PfadMaxLength);
            entity.Property(e => e.LetzterFehler).HasMaxLength(PostfachVerbindung.FehlerMaxLength);
            entity.Ignore(e => e.Aktiv);
            entity.Ignore(e => e.DisplayLabel);
            entity.HasOne<PostfachVerbindung>().WithMany().HasForeignKey(e => e.VerbindungId).OnDelete(DeleteBehavior.Restrict);

            // A folder belongs to one Mandant at a time: among the assigned ones it appears once, whoever asks.
            entity.HasIndex(e => new { e.VerbindungId, e.OrdnerKennung }).IsUnique().HasFilter("[GeloestAm] IS NULL");
            entity.HasIndex(e => new { e.MandantId, e.GeloestAm });
        });

        builder.Entity<PostfachNachricht>(entity =>
        {
            FahrtenModel.Table(entity, "PostfachNachrichten");
            entity.Property(e => e.NachrichtKennung).HasMaxLength(PostfachNachricht.NachrichtKennungMaxLength);
            entity.Property(e => e.Absender).HasMaxLength(PostfachNachricht.AbsenderMaxLength);
            entity.Property(e => e.Betreff).HasMaxLength(PostfachNachricht.BetreffMaxLength);
            MandantReferences.Refers<PostfachNachricht, PostfachOrdner>(entity, nameof(PostfachNachricht.OrdnerId));

            // What makes fetching repeatable: a mail of a folder has one row. Mails that came with a moved Beleg have no
            // folder here; the index leaves them out, and the service that moves reuses their row.
            entity.HasIndex(e => new { e.MandantId, e.OrdnerId, e.NachrichtKennung }).IsUnique().HasFilter("[OrdnerId] IS NOT NULL");
            entity.HasIndex(e => new { e.MandantId, e.AbgeholtAm });
            entity.HasIndex(e => new { e.MandantId, e.ErledigtAm });
        });

        builder.Entity<PostfachAnhang>(entity =>
        {
            FahrtenModel.Table(entity, "PostfachAnhaenge");
            entity.Property(e => e.AnhangKennung).HasMaxLength(PostfachAnhang.AnhangKennungMaxLength);
            entity.Property(e => e.Dateiname).HasMaxLength(PostfachAnhang.DateinameMaxLength);
            entity.Property(e => e.Ergebnis).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Art).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Erkennung).HasConversion<string>().HasMaxLength(EnumLength);
            MandantReferences.Refers<PostfachAnhang, PostfachNachricht>(entity, nameof(PostfachAnhang.NachrichtId));

            entity.HasIndex(e => new { e.MandantId, e.NachrichtId, e.Nr }).IsUnique();

            // The mail a Beleg came with, and the Belege the recognition still has to read.
            entity.HasIndex(e => new { e.MandantId, e.BelegId });
            entity.HasIndex(e => new { e.MandantId, e.Erkennung });
        });
    }
}
