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
            Abgleichsgrund.Teilbetrag => "Teil des noch unbezahlten Betrags",
            Abgleichsgrund.PartnerIban => "IBAN gehört dem Geschäftspartner",
            Abgleichsgrund.PartnerRegel => "gelernte Regel nennt den Geschäftspartner",
            Abgleichsgrund.PartnerName => "Name passt zum Geschäftspartner",
            Abgleichsgrund.PartnerBank => "Geschäftspartner ist die Bank des Kontos",
            Abgleichsgrund.Belegnummer => $"Belegnummer {begruendung.Wert} steht im Text",
            Abgleichsgrund.ZahlungsdatumGleich => "Buchung ist am selben Tag bezahlt",
            Abgleichsgrund.ZahlungsdatumNahe => $"Zahlungsdatum der Buchung {Tage(begruendung.Tage)} daneben",
            Abgleichsgrund.ZahlungsdatumAbweichend =>
                $"laut Buchung bezahlt am {Datum(begruendung.Tag)}, laut Bank am {Datum(begruendung.Banktag)} – {Tage(begruendung.Tage)} auseinander, bitte prüfen",
            Abgleichsgrund.DatumNahe => begruendung.Tage is 0 ? "am Tag des Belegs" : $"{Tage(begruendung.Tage)} nach Beleg oder Fälligkeit",
            Abgleichsgrund.MehrereMoeglich => "mehrere Kombinationen möglich – bitte prüfen",
            Abgleichsgrund.Saldo => "Buchungen desselben Partners in beide Richtungen ergeben zusammen den Betrag – bitte prüfen",
            Abgleichsgrund.SaldoPosten => $"{begruendung.Wert}: {MitVorzeichen(begruendung.Betrag ?? 0m)}",
            Abgleichsgrund.Gegenbuchung => "umgekehrter Betrag derselben Gegenseite",
            Abgleichsgrund.RegelKeinGeschaeftsfall => "gelernte Regel: kein Geschäftsfall",
            Abgleichsgrund.Kontoabschluss => Enum.TryParse<KontoabschlussArt>(begruendung.Wert, out var art) ? Kontoabschlusstext(art) : "von der Bank selbst gebucht",
            _ => begruendung.Grund.ToString(),
        };
    }

    /// <summary>What a line the bank writes on its own is, as the reason of a proposal says it.</summary>
    public static string Kontoabschlusstext(KontoabschlussArt art) => art switch
    {
        KontoabschlussArt.Spesen => "Kontoführung oder Spesen der Bank",
        KontoabschlussArt.Habenzinsen => "Habenzinsen der Bank",
        KontoabschlussArt.Sollzinsen => "Sollzinsen der Bank",
        _ => "Kapitalertragsteuer, die die Bank von den Zinsen einbehält",
    };

    /// <summary>„+80,00 €“, „−17,14 €“: an amount of the account with its direction.</summary>
    public static string MitVorzeichen(decimal betrag) => betrag < 0m ? $"−{Betrag(-betrag)}" : $"+{Betrag(betrag)}";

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

    private static string Datum(DateOnly? tag) => tag is { } wert ? Datum(wert) : "?";
}
