using System.Globalization;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Meldungen;

public enum MeldezeitraumArt
{
    Monat,
    Quartal,
}

/// <summary>One figure as it was reported: the Kennzahl of form U30, the amount typed in and, where the form shows it, the tax on it.</summary>
public sealed record UvaKennzahlWert(string Kennzahl, decimal Betrag, decimal? Steuer = null)
{
    public const int KennzahlMaxLength = 10;

    public override string ToString() =>
        Steuer is { } steuer
            ? string.Create(CultureInfo.InvariantCulture, $"{Kennzahl}: {Betrag:0.00} (Steuer {steuer:0.00})")
            : string.Create(CultureInfo.InvariantCulture, $"{Kennzahl}: {Betrag:0.00}");
}

/// <summary>
/// A Meldezeitraum of a Mandant that was reported with an UVA: which period, when, by whom, and
/// the figures exactly as reported. Periods that are still open are not stored; they follow from
/// the calendar and the Steuerprofil.
/// </summary>
/// <remarks>
/// <para>
/// The figures are a snapshot: what was reported stays readable exactly so, even when rules or
/// data change later. A report is never changed or deleted. A later correction is a report of its
/// own (Berichtigung) that refers to the one it corrects; each report is corrected at most once,
/// so the reports of a period form a chain whose end is what counts now.
/// </para>
/// <para>
/// Reporting is what locks the Buchungen of the period: each of them is marked Gemeldet with this report.
/// </para>
/// </remarks>
public sealed class UvaMeldung : IBuchhaltungsdaten
{
    public const int RegelwerkMaxLength = 40;
    public const int MaxKennzahlen = 100;

    private static readonly string[] MonthNames =
    [
        "Jänner", "Februar", "März", "April", "Mai", "Juni", "Juli", "August", "September", "Oktober", "November", "Dezember",
    ];

    private UvaMeldung()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public int Jahr { get; private set; }

    public MeldezeitraumArt ZeitraumArt { get; private set; }

    /// <summary>1 to 4 for a quarter, 1 to 12 for a month.</summary>
    public int Periode { get; private set; }

    /// <summary>The day it was reported in FinanzOnline, as the person says.</summary>
    public DateOnly GemeldetAm { get; private set; }

    /// <summary>The person who marked the period as reported.</summary>
    public Guid RecordedBy { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    /// <summary>The figures as reported, in the order of the form.</summary>
    public IReadOnlyList<UvaKennzahlWert> Kennzahlen { get; private set; } = [];

    /// <summary>The result as Kennzahl 095 shows it: positive is Zahllast, negative is Guthaben (Überschuss).</summary>
    public decimal Ergebnis { get; private set; }

    /// <summary>Which version of the rule set calculated the figures, for explaining them later.</summary>
    public string? Regelwerk { get; private set; }

    /// <summary>Set on a Berichtigung: the report it corrects.</summary>
    public Guid? BerichtigtMeldungId { get; private set; }

    public bool IsBerichtigung => BerichtigtMeldungId is not null;

    public DateOnly Von => ZeitraumArt == MeldezeitraumArt.Quartal ? new DateOnly(Jahr, ((Periode - 1) * 3) + 1, 1) : new DateOnly(Jahr, Periode, 1);

    public DateOnly Bis => Von.AddMonths(ZeitraumArt == MeldezeitraumArt.Quartal ? 3 : 1).AddDays(-1);

    /// <summary>"4. Quartal 2026", "Oktober 2026".</summary>
    public string Bezeichnung => ZeitraumArt == MeldezeitraumArt.Quartal
        ? string.Create(CultureInfo.InvariantCulture, $"{Periode}. Quartal {Jahr}")
        : string.Create(CultureInfo.InvariantCulture, $"{MonthNames[Periode - 1]} {Jahr}");

    public string DisplayLabel => IsBerichtigung ? $"Berichtigung UVA {Bezeichnung}" : $"UVA {Bezeichnung}";

    /// <summary>The first report of a period.</summary>
    public static UvaMeldung Create(
        Guid id,
        Guid mandantId,
        int jahr,
        MeldezeitraumArt zeitraumArt,
        int periode,
        DateOnly gemeldetAm,
        IReadOnlyList<UvaKennzahlWert> kennzahlen,
        decimal ergebnis,
        string? regelwerk,
        Confirmation recorded)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty)
        {
            throw new ArgumentException("A report needs its ID and its Mandant.", nameof(id));
        }

        var check = new Checker().Year("jahr", jahr).Defined("zeitraumArt", (MeldezeitraumArt?)zeitraumArt);
        var lastPeriode = zeitraumArt == MeldezeitraumArt.Quartal ? 4 : 12;
        if (periode < 1 || periode > lastPeriode)
        {
            check.Add("periode", FieldErrorCode.OutOfRange);
        }

        CheckSnapshot(check, gemeldetAm, kennzahlen, ergebnis, regelwerk);
        if (recorded.UserId == Guid.Empty)
        {
            check.Add("recordedBy", FieldErrorCode.Required);
        }

        if (check.Errors.Count > 0)
        {
            throw new ArgumentException($"The report is not valid ({string.Join(", ", check.Errors.Select(error => $"{error.Field}: {error.Code}"))}).");
        }

        return new UvaMeldung
        {
            Id = id,
            MandantId = mandantId,
            Jahr = jahr,
            ZeitraumArt = zeitraumArt,
            Periode = periode,
            GemeldetAm = gemeldetAm,
            RecordedBy = recorded.UserId,
            RecordedAt = recorded.At,
            Kennzahlen = [.. kennzahlen.Select(kennzahl => kennzahl with { Kennzahl = kennzahl.Kennzahl.Trim() })],
            Ergebnis = ergebnis,
            Regelwerk = Checker.Clean(regelwerk),
        };
    }

    /// <summary>A correction of <paramref name="berichtigt"/>: the same period, the figures as now reported.</summary>
    public static UvaMeldung Berichtigung(
        Guid id,
        UvaMeldung berichtigt,
        DateOnly gemeldetAm,
        IReadOnlyList<UvaKennzahlWert> kennzahlen,
        decimal ergebnis,
        string? regelwerk,
        Confirmation recorded)
    {
        ArgumentNullException.ThrowIfNull(berichtigt);
        if (id == berichtigt.Id)
        {
            throw new ArgumentException("A Berichtigung is a report of its own and needs its own ID.", nameof(id));
        }

        var meldung = Create(id, berichtigt.MandantId, berichtigt.Jahr, berichtigt.ZeitraumArt, berichtigt.Periode, gemeldetAm, kennzahlen, ergebnis, regelwerk, recorded);
        meldung.BerichtigtMeldungId = berichtigt.Id;
        return meldung;
    }

    private static void CheckSnapshot(Checker check, DateOnly gemeldetAm, IReadOnlyList<UvaKennzahlWert> kennzahlen, decimal ergebnis, string? regelwerk)
    {
        check.Day("gemeldetAm", gemeldetAm, required: true)
            .Money("ergebnis", ergebnis, required: true)
            .Optional("regelwerk", regelwerk, RegelwerkMaxLength);
        if (kennzahlen is null || kennzahlen.Count == 0)
        {
            check.Add("kennzahlen", FieldErrorCode.Required);
            return;
        }

        if (kennzahlen.Count > MaxKennzahlen)
        {
            check.Add("kennzahlen", FieldErrorCode.TooMany, MaxKennzahlen);
        }

        foreach (var kennzahl in kennzahlen)
        {
            if (kennzahl is null)
            {
                check.Add("kennzahlen", FieldErrorCode.Required);
                continue;
            }

            check.Required("kennzahlen", kennzahl.Kennzahl, UvaKennzahlWert.KennzahlMaxLength)
                .Money("kennzahlen", kennzahl.Betrag, required: true)
                .Money("kennzahlen", kennzahl.Steuer, required: false);
        }

        if (kennzahlen.Where(kennzahl => kennzahl is not null).GroupBy(kennzahl => Checker.Clean(kennzahl.Kennzahl)).Any(group => group.Count() > 1))
        {
            check.Add("kennzahlen", FieldErrorCode.Duplicate);
        }
    }
}
