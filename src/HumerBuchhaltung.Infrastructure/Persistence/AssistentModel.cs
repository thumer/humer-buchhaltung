using HumerBuchhaltung.Domain.Assistent;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>Tables of the Assistent (schema <c>core</c>): threads, their messages and the cards of the answers.</summary>
/// <remarks>
/// Messages and cards refer to their thread and message by the pair (MandantId, Id), so the database refuses a message in a
/// thread of another Mandant. Nothing deletes a thread; a card names the Buchung it changes and what taking it over produced
/// without a reference the database enforces (a rejected Vorschlag is deleted, the card stays).
/// </remarks>
internal static class AssistentModel
{
    private const int EnumLength = 40;

    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<AssistentThread>(entity =>
        {
            FahrtenModel.Table(entity, "AssistentThreads");
            entity.Property(e => e.Titel).HasMaxLength(AssistentThread.TitelMaxLength);
            entity.Property(e => e.LaufSchritt).HasMaxLength(AssistentThread.SchrittMaxLength);
            entity.Property(e => e.PruefhinweisSchluessel).HasMaxLength(Domain.Pruefung.Pruefhinweis.SchluesselMaxLength);
            entity.Property(e => e.PruefhinweisZeitraum).HasMaxLength(Domain.Pruefung.Prueflauf.UmfangMaxLength);
            entity.Property(e => e.Version).IsConcurrencyToken();

            // The list of threads, the most recently active first.
            entity.HasIndex(e => new { e.MandantId, e.ArchiviertAm, e.ZuletztAktivAm });
        });

        builder.Entity<AssistentNachricht>(entity =>
        {
            FahrtenModel.Table(entity, "AssistentNachrichten");
            entity.Property(e => e.Rolle).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Art).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Quelle).HasMaxLength(AssistentNachricht.QuelleMaxLength);
            MandantReferences.Refers<AssistentNachricht, AssistentThread>(entity, nameof(AssistentNachricht.ThreadId));

            // The messages of a thread in order, and the tokens of a month.
            entity.HasIndex(e => new { e.MandantId, e.ThreadId, e.ErstelltAm });
            entity.HasIndex(e => new { e.MandantId, e.ErstelltAm });
        });

        builder.Entity<AssistentKarte>(entity =>
        {
            FahrtenModel.Table(entity, "AssistentKarten");
            entity.Property(e => e.Art).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Stand).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Titel).HasMaxLength(AssistentKarte.TitelMaxLength);
            entity.Property(e => e.Grund).HasMaxLength(AssistentKarte.GrundMaxLength);
            entity.Property(e => e.Version).IsConcurrencyToken();
            MandantReferences.Refers<AssistentKarte, AssistentThread>(entity, nameof(AssistentKarte.ThreadId));
            MandantReferences.Refers<AssistentKarte, AssistentNachricht>(entity, nameof(AssistentKarte.NachrichtId));
            entity.HasIndex(e => new { e.MandantId, e.ThreadId });
        });

        // Every call of the model, whoever made it: the one source of the monthly use.
        builder.Entity<AssistentVerbrauch>(entity =>
        {
            FahrtenModel.Table(entity, "AssistentVerbrauch");
            entity.Property(e => e.Zweck).HasMaxLength(AssistentVerbrauch.ZweckMaxLength);

            // Rows from before the cheap model was added are of the standard one.
            entity.Property(e => e.Stufe).HasConversion<string>().HasMaxLength(EnumLength).HasDefaultValue(ModellStufe.Standard);
            entity.HasIndex(e => new { e.MandantId, e.Am });
        });
    }
}
