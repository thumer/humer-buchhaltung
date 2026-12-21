using System.Globalization;
using HumerBuchhaltung.Application.Bank;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Regelwerk;
using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Infrastructure.Bank;

/// <summary>The person's choices for a new Buchung from a line; what is not given comes from rules, Vorlagen and the partner.</summary>
internal sealed record NeueBuchungWahl(Guid? PartnerId, Guid? KategorieId, string? Steuerschluessel, string? Belegnummer, BuchungArt? Art)
{
    public static NeueBuchungWahl Keine { get; } = new(null, null, null, null, null);
}

/// <summary>
/// Prepares a Buchung for a bank line without one: the partner (chosen, learned or recognised), the Kategorie (chosen, from
/// the learned rule, from an active Vorlage of that partner and Art, else the partner's default), the Steuerschlüssel (from
/// the Vorlage, else the partner's default), the amounts split by the rule set of the line's year, and as dates the day of
/// the line, paid through the bank. Nothing is guessed beyond that: what is missing is named, and the form opens with it.
/// </summary>
internal static class NeueBuchungAusBank
{
    public static BankNeueBuchung Vorbereiten(
        Bankbewegung zeile,
        BankVorschlag? vorschlag,
        NeueBuchungWahl wahl,
        IReadOnlyList<Geschaeftspartner> partner,
        IReadOnlyList<Kategorie> kategorien,
        IReadOnlyList<Vorlage> vorlagen)
    {
        var art = wahl.Art ?? vorschlag?.BuchungArt ?? (zeile.Betrag > 0 ? BuchungArt.Einnahme : BuchungArt.Ausgabe);
        var partnerId = wahl.PartnerId ?? vorschlag?.PartnerId;
        var gewaehlterPartner = partner.FirstOrDefault(entry => entry.Id == partnerId);
        var herkunft = new List<string>();
        if (gewaehlterPartner is not null && wahl.PartnerId is null && vorschlag is not null)
        {
            herkunft.Add(vorschlag.Gruende.Select(grund => grund.Grund).FirstOrDefault(grund => grund is Abgleichsgrund.PartnerIban or Abgleichsgrund.PartnerRegel or Abgleichsgrund.PartnerName or Abgleichsgrund.PartnerBank) switch
            {
                Abgleichsgrund.PartnerIban => "Geschäftspartner über die IBAN erkannt.",
                Abgleichsgrund.PartnerRegel => "Geschäftspartner aus der gelernten Regel.",
                Abgleichsgrund.PartnerBank => "Geschäftspartner ist die Bank des Kontos (laut Stammdaten des Kontos) – bitte prüfen.",
                _ => "Geschäftspartner über den Namen erkannt – bitte prüfen.",
            });
        }

        // Interest and KESt are no fee of the bank: what the bank's Vorlage or default says fits its fees only.
        var keineGebuehr = vorschlag?.Kontoabschluss is KontoabschlussArt.Habenzinsen or KontoabschlussArt.Kapitalertragsteuer;
        var kind = art == BuchungArt.Einnahme ? KategorieKind.Einnahme : KategorieKind.Ausgabe;
        var vorlage = gewaehlterPartner is null || keineGebuehr
            ? null
            : vorlagen.Where(entry => entry.IsActive && entry.GeschaeftspartnerId == gewaehlterPartner.Id && entry.Art == art).OrderBy(entry => entry.Bezeichnung, StringComparer.Ordinal).FirstOrDefault();
        Guid? kategorieId = wahl.KategorieId;
        if (kategorieId is null && vorschlag?.KategorieId is { } gelernt)
        {
            kategorieId = gelernt;
            herkunft.Add("Kategorie aus der gelernten Regel.");
        }

        if (kategorieId is null && vorlage is not null)
        {
            kategorieId = vorlage.KategorieId;
            herkunft.Add($"Kategorie und Steuerschlüssel aus der Vorlage „{vorlage.Bezeichnung}“.");
        }

        if (kategorieId is null && !keineGebuehr && gewaehlterPartner?.DefaultKategorieId is { } standard)
        {
            kategorieId = standard;
            herkunft.Add("Kategorie aus dem Geschäftspartner.");
        }

        // Fees and interest paid: the one active Kategorie of the Mandant that feeds the line for them in the year.
        if (kategorieId is null && vorschlag?.Kontoabschluss is KontoabschlussArt.Spesen or KontoabschlussArt.Sollzinsen
            && kategorien.Where(entry => entry.IsActive && !entry.NichtAnsetzbar && entry.Kind == KategorieKind.Ausgabe && entry.AuswertungszeileFor(zeile.Buchungsdatum.Year) == Kontoabschluss.AuswertungszeileGebuehren).Take(2).ToList() is [var einzige])
        {
            kategorieId = einzige.Id;
            herkunft.Add($"Kategorie „{einzige.Name}“: die einzige für Versicherungen, Gebühren und Zinsen.");
        }

        var kategorie = kategorien.FirstOrDefault(entry => entry.Id == kategorieId && entry.Kind == kind);
        var code = Checker.Clean(wahl.Steuerschluessel) ?? vorlage?.Steuerschluessel ?? (keineGebuehr ? null : gewaehlterPartner?.DefaultSteuerschluessel);
        var brutto = art == BuchungArt.Einnahme ? zeile.Betrag : -zeile.Betrag;
        var betraege = code is null ? null : Betragsvorschlag.Berechne(zeile.Buchungsdatum.Year, [new BetragsEingabe(code, Betragsart.Brutto, brutto, null, null)])?.Positionen[0];

        var fehlt = new List<string>();
        if (gewaehlterPartner is null)
        {
            fehlt.Add("Geschäftspartner");
        }

        if (kategorie is null)
        {
            fehlt.Add("Kategorie");
        }

        if (betraege is null)
        {
            fehlt.Add(Regelwerke.Exists(zeile.Buchungsdatum.Year) ? "Steuerschlüssel" : $"Regelwerk {zeile.Buchungsdatum.Year.ToString(CultureInfo.InvariantCulture)}");
        }

        var position = new BuchungPositionData(
            Kuerzen(zeile.Verwendungszweck ?? zeile.Zahlungsreferenz ?? zeile.Gegenpartei, Limits.Text),
            kategorie?.Id,
            code,
            betraege?.Netto,
            betraege?.Umsatzsteuer,
            betraege?.Brutto ?? brutto,
            null);
        var eingabe = new BuchungEingabe(
            art,
            gewaehlterPartner?.Id,
            Belegnummer(zeile, wahl.Belegnummer),
            zeile.Buchungsdatum,
            null,
            zeile.Buchungsdatum,
            Zahlungsweg.Bank,
            vorlage?.TechnischeAnlageId,
            null,
            [position],
            Herkunft.Bank);
        return new BankNeueBuchung(eingabe, gewaehlterPartner?.Name, kategorie?.Name, fehlt.Count == 0, fehlt, herkunft);
    }

    /// <summary>
    /// The number the bank line carries for the document (the payment reference), else „Bank“ and the day; at most as long as
    /// a Belegnummer may be. The payer's reference (Auftraggeberreferenz) is not taken: with one payer it is the number of
    /// the document, with another a running number of the transfer, and nothing in the line says which. Taken as the
    /// Belegnummer, it stood beside the real number of the Beleg that came later and hid that both were the same case.
    /// </summary>
    public static string Belegnummer(Bankbewegung zeile, string? gewaehlt)
    {
        var nummer = Checker.Clean(gewaehlt) ?? Checker.Clean(zeile.Zahlungsreferenz);
        if (nummer is null || nummer.Length > Limits.Number)
        {
            nummer = Checker.Clean(gewaehlt) is { Length: <= Limits.Number } eigene ? eigene : Belegnummern.BankPlaceholder(zeile.Buchungsdatum);
        }

        return nummer;
    }

    private static string? Kuerzen(string? text, int maxLength) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Length <= maxLength ? text : text[..maxLength].TrimEnd();
}
