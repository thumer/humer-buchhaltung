using HumerBuchhaltung.Domain.Steuerwissen;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>
/// Tables of the Steuerwissen (schema <c>core</c>): general Unterlagen and their sections, which belong to no Mandant, and
/// the Unterlagen and sections of a Mandant in tables of their own – so the filter of the Mandant stays as strict as
/// everywhere, instead of a table with an optional Mandant. And the use of the model for what belongs to no Mandant.
/// </summary>
internal static class SteuerwissenModel
{
    private const string Schema = "core";
    private const int EnumLength = 40;

    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<Unterlage>(entity =>
        {
            entity.ToTable("Unterlagen", Schema);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();
            Fassung(entity);
            entity.HasIndex(e => new { e.JahrVon, e.JahrBis });
        });

        builder.Entity<UnterlageAbschnitt>(entity =>
        {
            entity.ToTable("UnterlageAbschnitte", Schema);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();
            Abschnitt(entity);
            entity.HasOne<Unterlage>().WithMany().HasForeignKey(e => e.UnterlageId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.UnterlageId, e.Nr }).IsUnique();
        });

        builder.Entity<MandantUnterlage>(entity =>
        {
            FahrtenModel.Table(entity, "MandantUnterlagen");
            Fassung(entity);
            entity.HasIndex(e => new { e.MandantId, e.JahrVon, e.JahrBis });
        });

        builder.Entity<MandantUnterlageAbschnitt>(entity =>
        {
            FahrtenModel.Table(entity, "MandantUnterlageAbschnitte");
            Abschnitt(entity);
            MandantReferences.Refers<MandantUnterlageAbschnitt, MandantUnterlage>(entity, nameof(MandantUnterlageAbschnitt.UnterlageId));
            entity.HasIndex(e => new { e.MandantId, e.UnterlageId, e.Nr }).IsUnique();
        });

        builder.Entity<AllgemeinerVerbrauch>(entity =>
        {
            entity.ToTable("AllgemeinerVerbrauch", Schema);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Zweck).HasMaxLength(AllgemeinerVerbrauch.ZweckMaxLength);
            entity.HasIndex(e => e.Am);
        });
    }

    private static void Fassung<TEntity>(EntityTypeBuilder<TEntity> entity)
        where TEntity : UnterlageFassung
    {
        entity.Property(e => e.Titel).HasMaxLength(UnterlageFassung.TitelMaxLength);
        entity.Property(e => e.Art).HasConversion<string>().HasMaxLength(EnumLength);
        entity.Property(e => e.Herausgeber).HasMaxLength(UnterlageFassung.HerausgeberMaxLength);
        entity.Property(e => e.QuelleAdresse).HasMaxLength(UnterlageFassung.AdresseMaxLength);
        entity.Property(e => e.Datei).HasMaxLength(200);
        entity.Property(e => e.MediaType).HasMaxLength(100);
        entity.Property(e => e.Dateiname).HasMaxLength(UnterlageFassung.DateinameMaxLength);
        entity.Property(e => e.Vorbereitung).HasConversion<string>().HasMaxLength(EnumLength);
        entity.Property(e => e.Texterkennung).HasConversion<string>().HasMaxLength(EnumLength);
        entity.Property(e => e.TexterkennungProblem).HasConversion<string>().HasMaxLength(EnumLength);
        entity.Property(e => e.Version).IsConcurrencyToken();
        entity.Ignore(e => e.Durchsuchbar);
    }

    private static void Abschnitt<TEntity>(EntityTypeBuilder<TEntity> entity)
        where TEntity : UnterlagenAbschnitt
    {
        entity.Property(e => e.Ueberschrift).HasMaxLength(UnterlagenAbschnitt.UeberschriftMaxLength);
        entity.Property(e => e.Text).HasMaxLength(UnterlagenAbschnitt.MaxZeichen);
    }
}
