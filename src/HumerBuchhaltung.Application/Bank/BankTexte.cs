using System.Globalization;
using HumerBuchhaltung.Domain.Bank;

namespace HumerBuchhaltung.Application.Bank;

/// <summary>The sentences the screens show for the reasons of a proposal and for the reading of a statement.</summary>
public static class BankTexte
{
    private static readonly CultureInfo Austrian = CultureInfo.GetCultureInfo("de-AT");

    /// <summary>Why a proposal fits, in a short sentence.</summary>
    public static string Begruendung(Begruendung begruendung)
    {
        ArgumentNullException.ThrowIfNull(begruendung);
        return begruendung.Grund switch
        {
            Abgleichsgrund.BetragGleich => "Betrag stimmt auf den Cent",
            Abgleichsgrund.SummeGleich => $"Summe von {begruendung.Wert} Buchungen stimmt auf den Cent",
            Abgleichsgrund.Teilbetrag => "Teil des offenen Betrags",
            Abgleichsgrund.PartnerIban => "IBAN gehört dem Geschäftspartner",
            Abgleichsgrund.PartnerRegel => "gelernte Regel nennt den Geschäftspartner",
            Abgleichsgrund.PartnerName => "Name passt zum Geschäftspartner",
            Abgleichsgrund.Belegnummer => $"Belegnummer {begruendung.Wert} steht im Text",
            Abgleichsgrund.ZahlungsdatumGleich => "Buchung ist am selben Tag bezahlt",
            Abgleichsgrund.ZahlungsdatumNahe => $"Zahlungsdatum der Buchung {Tage(begruendung.Tage)} daneben",
            Abgleichsgrund.DatumNahe => begruendung.Tage is 0 ? "am Tag des Belegs" : $"{Tage(begruendung.Tage)} nach Beleg oder Fälligkeit",
            Abgleichsgrund.MehrereMoeglich => "mehrere Kombinationen möglich – bitte prüfen",
            Abgleichsgrund.Gegenbuchung => "umgekehrter Betrag derselben Gegenseite",
            Abgleichsgrund.RegelKeinGeschaeftsfall => "gelernte Regel: kein Geschäftsfall",
            _ => begruendung.Grund.ToString(),
        };
    }

    public static string Grund(KeinGeschaeftsfallGrund grund) => grund switch
    {
        KeinGeschaeftsfallGrund.Privat => "Privat (Entnahme oder Einlage)",
        KeinGeschaeftsfallGrund.Umbuchung => "Umbuchung zwischen eigenen Konten",
        KeinGeschaeftsfallGrund.Rueckbuchung => "Rückbuchung",
        _ => "Sonstiges",
    };

    /// <summary>„3 Tage“, „1 Tag“.</summary>
    public static string Tage(int? tage) => tage is 1 ? "1 Tag" : string.Create(Austrian, $"{tage ?? 0} Tage");

    public static string Betrag(decimal betrag) => string.Create(Austrian, $"{betrag:#,##0.00} €");

    public static string Datum(DateOnly tag) => tag.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
}
