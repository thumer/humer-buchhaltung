using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Jahresabschluss;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Jahresabschluss;

/// <summary>
/// The master data that calculates something of a closed year stays as it is for that year (S1-14). Only what feeds a
/// figure is locked; names, notes and contact details stay free. Locked are:
/// <list type="bullet">
/// <item>a Kategorie used by a Buchung of a closed year's Einnahmen-Ausgaben-Rechnung: its line and Kennzahl for that year,
/// its Art, and whether and why it is not entered;</item>
/// <item>a Steuerprofil whose time of validity covers a closed year (Gewinnermittlung, Umsatzsteuer, UVA, Versteuerung);</item>
/// <item>a distribution key (Beteiligungen) whose time of validity covers a closed year: the Gewinnverteilung.</item>
/// </list>
/// What stays free on purpose is described in docs/JAHRESABSCHLUSS.md. A refusal is a field error
/// <see cref="FieldErrorCode.JahrAbgeschlossen"/> naming the year.
/// </summary>
internal static class StammdatenSperre
{
    /// <summary>
    /// The refusals for a change of master data from <paramref name="vorher"/> to <paramref name="nachher"/> (null before:
    /// created; null after: deleted). Empty for kinds that calculate nothing of a past year, and while no year is closed.
    /// </summary>
    public static async Task<IReadOnlyList<FieldError>> PruefenAsync<TData>(AppDbContext context, Guid? id, TData? vorher, TData? nachher, CancellationToken cancellationToken)
    {
        var art = (object?)vorher ?? nachher;
        if (art is not (KategorieData or SteuerprofilData))
        {
            return [];
        }

        var abgeschlossen = await Jahresabschluesse.JahreAsync(context, cancellationToken);
        if (abgeschlossen.Count == 0)
        {
            return [];
        }

        return art switch
        {
            KategorieData => id is { } kategorieId && vorher is KategorieData alt && nachher is KategorieData neu
                ? await KategorieAsync(context, kategorieId, alt, neu, abgeschlossen, cancellationToken)
                : [],
            _ => await SteuerprofilAsync(context, id, vorher as SteuerprofilData, nachher as SteuerprofilData, abgeschlossen, cancellationToken),
        };
    }

    /// <summary>Storing or deleting the distribution key that starts on <paramref name="ab"/>; <paramref name="neu"/> null: deleting.</summary>
    public static async Task<IReadOnlyList<FieldError>> VerteilungAsync(AppDbContext context, DateOnly ab, VerteilungData? neu, CancellationToken cancellationToken)
    {
        var abgeschlossen = await Jahresabschluesse.JahreAsync(context, cancellationToken);
        if (abgeschlossen.Count == 0)
        {
            return [];
        }

        var alle = await context.Set<Beteiligung>().AsNoTracking().ToListAsync(cancellationToken);
        var bisher = alle.Where(beteiligung => beteiligung.ValidFrom == ab).Select(beteiligung => (beteiligung.PersonId, beteiligung.SharePercent)).ToHashSet();
        var danach = (neu?.Anteile ?? []).Select(anteil => (anteil.PersonId ?? Guid.Empty, anteil.SharePercent ?? 0m)).ToHashSet();
        if (neu is not null && bisher.SetEquals(danach))
        {
            return [];
        }

        var naechstes = alle.Where(beteiligung => beteiligung.ValidFrom > ab).Select(beteiligung => (DateOnly?)beteiligung.ValidFrom).Min();
        return AbgeschlossenesJahr.ErstesBetroffenes(ab, naechstes, abgeschlossen) is { } jahr ? [Fehler("validFrom", jahr)] : [];
    }

    private static async Task<IReadOnlyList<FieldError>> KategorieAsync(AppDbContext context, Guid id, KategorieData alt, KategorieData neu, IReadOnlySet<int> abgeschlossen, CancellationToken cancellationToken)
    {
        var verwendet = await GenutzteJahreAsync(context, id, cancellationToken);
        var betroffen = verwendet.Where(abgeschlossen.Contains).Order().ToList();
        if (betroffen.Count == 0)
        {
            return [];
        }

        var fehler = new List<FieldError>();
        if (alt.Kind != neu.Kind)
        {
            fehler.Add(Fehler("kind", betroffen[0]));
        }

        if (alt.NichtAnsetzbar != neu.NichtAnsetzbar)
        {
            fehler.Add(Fehler("nichtAnsetzbar", betroffen[0]));
        }

        if (!string.Equals(Checker.Clean(alt.NichtAnsetzbareKostenart), Checker.Clean(neu.NichtAnsetzbareKostenart), StringComparison.Ordinal))
        {
            fehler.Add(Fehler("nichtAnsetzbareKostenart", betroffen[0]));
        }

        if (betroffen.FirstOrDefault(jahr => !Gleich(alt.Auswertungszeilen, neu.Auswertungszeilen, eintrag => eintrag.Jahr == jahr, eintrag => eintrag.Zeile)) is var zeile and > 0)
        {
            fehler.Add(Fehler("auswertungszeilen", zeile));
        }

        if (betroffen.FirstOrDefault(jahr => !Gleich(alt.Kennzahlen, neu.Kennzahlen, eintrag => eintrag.Jahr == jahr, eintrag => $"{eintrag.Formular}/{eintrag.Kennzahl}")) is var kennzahl and > 0)
        {
            fehler.Add(Fehler("kennzahlen", kennzahl));
        }

        return fehler;
    }

    /// <summary>The years whose Einnahmen-Ausgaben-Rechnung a confirmed Buchung with this Kategorie counts in.</summary>
    private static async Task<HashSet<int>> GenutzteJahreAsync(AppDbContext context, Guid kategorieId, CancellationToken cancellationToken)
    {
        var buchungIds = context.Set<BuchungPosition>().Where(position => position.KategorieId == kategorieId).Select(position => position.BuchungId);
        var zahlungen = await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(buchung => buchung.Status != BuchungStatus.Vorschlag && buchungIds.Contains(buchung.Id))
            .Select(buchung => new { buchung.EaJahr, buchung.Zahlungsdatum })
            .ToListAsync(cancellationToken);
        return [.. zahlungen.Select(entry => AbgeschlossenesJahr.EaJahrVon(entry.EaJahr, entry.Zahlungsdatum)).OfType<int>()];
    }

    private static async Task<IReadOnlyList<FieldError>> SteuerprofilAsync(AppDbContext context, Guid? id, SteuerprofilData? alt, SteuerprofilData? neu, IReadOnlySet<int> abgeschlossen, CancellationToken cancellationToken)
    {
        // The note calculates nothing.
        if (alt is not null && neu is not null && alt with { Note = null } == neu with { Note = null })
        {
            return [];
        }

        var andere = await context.Set<Steuerprofil>().AsNoTracking()
            .Where(profil => id == null || profil.Id != id)
            .Select(profil => profil.ValidFrom)
            .ToListAsync(cancellationToken);
        int? Betroffen(DateOnly? ab) =>
            ab is { } tag ? AbgeschlossenesJahr.ErstesBetroffenes(tag, andere.Where(other => other > tag).Select(other => (DateOnly?)other).Min(), abgeschlossen) : null;

        return new[] { Betroffen(alt?.ValidFrom), Betroffen(neu?.ValidFrom) }.OfType<int>().Order().FirstOrDefault() is var jahr and > 0
            ? [Fehler("validFrom", jahr)]
            : [];
    }

    private static bool Gleich<T>(IReadOnlyList<T>? alt, IReadOnlyList<T>? neu, Func<T, bool> imJahr, Func<T, string> wert) =>
        (alt ?? []).Where(imJahr).Select(wert).Order(StringComparer.Ordinal).SequenceEqual((neu ?? []).Where(imJahr).Select(wert).Order(StringComparer.Ordinal), StringComparer.Ordinal);

    private static FieldError Fehler(string field, int jahr) => new(field, FieldErrorCode.JahrAbgeschlossen, jahr);
}
