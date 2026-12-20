using System.Globalization;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Bank;

/// <summary>
/// A bank line as the matching looks at it. <see cref="Bankname"/> is the bank that keeps the account of the line, as the
/// master data name it; it lets a fee or interest line find the bank as its partner (<see cref="Kontoabschluss"/>).
/// </summary>
public sealed record AbgleichZeile(Guid Id, DateOnly Buchungsdatum, decimal Betrag, string Text, BankzeileTeile Teile, string? Bankname = null);

/// <summary>
/// A confirmed Buchung that a bank line might pay. <see cref="Zugeordnet"/> is what lines assigned so far bring, with the sign
/// of the account; <see cref="FaelligAm"/> is the due day of its invoice where it has one.
/// </summary>
public sealed record AbgleichBuchung(
    Guid Id,
    BuchungArt Art,
    Guid PartnerId,
    string Belegnummer,
    DateOnly Belegdatum,
    DateOnly? FaelligAm,
    DateOnly? Zahlungsdatum,
    Zahlungsweg Zahlungsweg,
    decimal Brutto,
    decimal Zugeordnet)
{
    /// <summary>The full amount as it shows on the account: an Einnahme comes in, an Ausgabe goes out (a credit note the other way).</summary>
    public decimal Erwartet => Art == BuchungArt.Einnahme ? Brutto : -Brutto;

    /// <summary>What is still to come, with the sign of the account.</summary>
    public decimal Offen => Erwartet - Zugeordnet;
}

/// <summary>A partner of the Mandant with the IBANs it is known by (master data).</summary>
public sealed record AbgleichPartner(Guid Id, string Name, IReadOnlyList<string> Ibans);

/// <summary>How the partner of a line was recognised; the strongest first.</summary>
public enum PartnerQuelle
{
    /// <summary>The IBAN of the other side is one of the partner's IBANs in the master data.</summary>
    Iban,

    /// <summary>A learned rule names the partner for the line's feature.</summary>
    Regel,

    /// <summary>The name of the other side matches the partner's name.</summary>
    Name,
}

public sealed record ErkannterPartner(Guid PartnerId, PartnerQuelle Quelle);

/// <summary>Why a candidate fits; the interface says it in words.</summary>
public enum Abgleichsgrund
{
    /// <summary>The amount is exactly the open amount of the Buchung.</summary>
    BetragGleich,

    /// <summary>The amount is exactly the sum of the open amounts of several Buchungen of one partner.</summary>
    SummeGleich,

    /// <summary>The amount is less than the open amount: a part payment.</summary>
    Teilbetrag,

    PartnerIban,
    PartnerRegel,
    PartnerName,

    /// <summary>The Belegnummer (invoice number) stands in the text of the line; <see cref="Begruendung.Wert"/> names it.</summary>
    Belegnummer,

    /// <summary>The Buchung is paid already on this very day.</summary>
    ZahlungsdatumGleich,

    /// <summary>The Buchung is paid already, a few days off (<see cref="Begruendung.Tage"/>).</summary>
    ZahlungsdatumNahe,

    /// <summary>
    /// The Buchung is paid already on a day far from the line's (<see cref="Begruendung.Tag"/> against
    /// <see cref="Begruendung.Banktag"/>); proposed only with the exact amount and its number or a sure partner, never clear.
    /// </summary>
    ZahlungsdatumAbweichend,

    /// <summary>The line comes a few days after the Belegdatum or due day (<see cref="Begruendung.Tage"/>).</summary>
    DatumNahe,

    /// <summary>Several sets of Buchungen add up to the amount; the one shown is the most likely.</summary>
    MehrereMoeglich,

    /// <summary>The line is the net of Buchungen of one partner in both directions (a credit and its reversal); never clear.</summary>
    Saldo,

    /// <summary>One Buchung of a net (<see cref="Saldo"/>): <see cref="Begruendung.Wert"/> its number, <see cref="Begruendung.Betrag"/> its part with the sign of the account.</summary>
    SaldoPosten,

    /// <summary>An earlier line of the same other side with the opposite amount: a returned payment.</summary>
    Gegenbuchung,

    /// <summary>A learned rule says the line is no business transaction.</summary>
    RegelKeinGeschaeftsfall,

    /// <summary>A line the bank writes on its own account (<see cref="Begruendung.Wert"/> names the <see cref="KontoabschlussArt"/>).</summary>
    Kontoabschluss,

    /// <summary>The partner is the bank that keeps the account (by the bank's name in the master data).</summary>
    PartnerBank,
}

/// <summary>
/// One reason of a proposal. <see cref="Wert"/>, <see cref="Tage"/>, <see cref="Tag"/>, <see cref="Banktag"/> and
/// <see cref="Betrag"/> carry what the sentence names, depending on <see cref="Grund"/>.
/// </summary>
public sealed record Begruendung(Abgleichsgrund Grund, string? Wert = null, int? Tage = null, DateOnly? Tag = null, DateOnly? Banktag = null, decimal? Betrag = null);

public enum KandidatArt
{
    Einzeln,
    Sammelzahlung,
    Teilzahlung,
}

/// <summary>A Buchung of a candidate and the part of the line (sign of the account) that would pay it.</summary>
public sealed record KandidatPosten(Guid BuchungId, decimal Betrag);

/// <summary>
/// One way to clear a line with Buchungen, with its points and reasons. <see cref="Eindeutig"/>: the best by a clear margin,
/// with the exact amount and the partner or the Belegnummer – still only a proposal a person confirms.
/// </summary>
public sealed record AbgleichKandidat(KandidatArt Art, IReadOnlyList<KandidatPosten> Posten, int Punkte, IReadOnlyList<Begruendung> Gruende, bool Eindeutig);

/// <summary>
/// The rules that propose Buchungen for a bank line, as pure functions (docs/BANKIMPORT.md, „Abgleich“). They rank, they
/// never decide: every candidate is confirmed by a person.
/// </summary>
/// <remarks>
/// Points: exact amount 50 (a sum 50, a part 25); partner by IBAN 30, by rule 30, by name 15; Belegnummer in the text 35;
/// already paid on the same day 20, within 7 days 10; within 30 days of the Belegdatum or due day 10, else within the window 5.
/// Window: from 20 days before the Belegdatum to 120 days after it (or after the due day); a Buchung paid already within
/// 10 days of its payment – farther off only with the exact amount and its Belegnummer in the text, or with a partner known
/// by IBAN or rule and the line in the window of the Beleg; then the reason names both days and it is never eindeutig.
/// Eindeutig: at least 80 points, at least 20 more than the next, exact amount. Belegnummern are found in the text as a
/// person reads them (<see cref="Belegnummern.ImText"/>: without leading zeros, blanks or separators).
/// </remarks>
public static class Bankabgleich
{
    public const int MaxKandidaten = 5;
    private const int EindeutigAb = 80;
    private const int Abstand = 20;
    private const int MaxSammel = 6;
    private const int MaxSammelBuchungen = 14;

    /// <summary>The partners the line belongs to, the strongest recognition first, each partner once.</summary>
    public static IReadOnlyList<ErkannterPartner> PartnerErkennen(BankzeileTeile teile, IReadOnlyList<AbgleichPartner> partner, IReadOnlyList<Bankregel> regeln)
    {
        ArgumentNullException.ThrowIfNull(teile);
        ArgumentNullException.ThrowIfNull(partner);
        ArgumentNullException.ThrowIfNull(regeln);
        var erkannt = new List<ErkannterPartner>();
        if (teile.GegenIban is { } iban)
        {
            erkannt.AddRange(partner.Where(p => p.Ibans.Any(eigene => Buchungstext.Kompakt(eigene) == iban)).Select(p => new ErkannterPartner(p.Id, PartnerQuelle.Iban)));
        }

        erkannt.AddRange(regeln
            .Where(regel => regel.Ergebnis == BankregelErgebnis.Partner && regel.GeschaeftspartnerId is not null && regel.Passt(teile))
            .Select(regel => new ErkannterPartner(regel.GeschaeftspartnerId!.Value, PartnerQuelle.Regel)));

        var name = Buchungstext.Vergleichsform(teile.Gegenpartei);
        if (name.Length > 0)
        {
            erkannt.AddRange(partner.Where(p => NamePasst(name, p.Name)).Select(p => new ErkannterPartner(p.Id, PartnerQuelle.Name)));
        }

        return [.. erkannt.GroupBy(entry => entry.PartnerId).Select(gruppe => gruppe.MinBy(entry => entry.Quelle)!).OrderBy(entry => entry.Quelle)];
    }

    /// <summary>
    /// The candidates for <paramref name="zeile"/> among <paramref name="buchungen"/> (confirmed, not cancelled, not fully
    /// assigned), best first, at most <see cref="MaxKandidaten"/>.
    /// </summary>
    public static IReadOnlyList<AbgleichKandidat> Kandidaten(AbgleichZeile zeile, IReadOnlyList<AbgleichBuchung> buchungen, IReadOnlyList<ErkannterPartner> partner)
    {
        ArgumentNullException.ThrowIfNull(zeile);
        ArgumentNullException.ThrowIfNull(buchungen);
        ArgumentNullException.ThrowIfNull(partner);
        if (zeile.Betrag == 0m)
        {
            return [];
        }

        var kandidaten = new List<AbgleichKandidat>();
        var offen = buchungen.Where(buchung => buchung.Offen != 0m).ToList();
        var passend = offen.Where(buchung => Math.Sign(buchung.Offen) == Math.Sign(zeile.Betrag)).ToList();
        foreach (var buchung in passend)
        {
            var gruende = new List<Begruendung>();
            var punkte = 0;
            var partnerGrund = PartnerGrund(buchung.PartnerId, partner);
            if (partnerGrund is { } p)
            {
                gruende.Add(p.Begruendung);
                punkte += p.Punkte;
            }

            var beleg = Belegnummern.ImText(buchung.Belegnummer, zeile.Text);
            if (beleg)
            {
                gruende.Add(new Begruendung(Abgleichsgrund.Belegnummer, buchung.Belegnummer));
                punkte += 35;
            }

            var datum = DatumPunkte(zeile.Buchungsdatum, buchung) ?? ZahlungFernAb(zeile, buchung, beleg, partnerGrund?.Begruendung.Grund);
            if (datum is null && !beleg)
            {
                continue;
            }

            if (datum is { } d)
            {
                gruende.Add(d.Begruendung);
                punkte += d.Punkte;
            }

            if (buchung.Offen == zeile.Betrag)
            {
                gruende.Insert(0, new Begruendung(Abgleichsgrund.BetragGleich));
                kandidaten.Add(new AbgleichKandidat(KandidatArt.Einzeln, [new KandidatPosten(buchung.Id, zeile.Betrag)], punkte + 50, gruende, false));
            }
            else if (Math.Abs(zeile.Betrag) < Math.Abs(buchung.Offen) && (partnerGrund is { Begruendung.Grund: not Abgleichsgrund.PartnerName } || beleg) && buchung.Zahlungsdatum is null)
            {
                // A part only where the line clearly belongs to the Buchung: its partner by IBAN or rule, or its number.
                gruende.Insert(0, new Begruendung(Abgleichsgrund.Teilbetrag));
                kandidaten.Add(new AbgleichKandidat(KandidatArt.Teilzahlung, [new KandidatPosten(buchung.Id, zeile.Betrag)], punkte + 25, gruende, false));
            }
        }

        if (Sammelzahlung(zeile, offen, partner) is { } sammel)
        {
            kandidaten.Add(sammel);
        }

        var sortiert = kandidaten
            .OrderByDescending(kandidat => kandidat.Punkte)
            .ThenBy(kandidat => kandidat.Art)
            .Take(MaxKandidaten)
            .ToList();
        if (sortiert.Count > 0
            && sortiert[0] is { Art: KandidatArt.Einzeln or KandidatArt.Sammelzahlung, Punkte: >= EindeutigAb } bester
            && !bester.Gruende.Any(grund => grund.Grund is Abgleichsgrund.MehrereMoeglich or Abgleichsgrund.ZahlungsdatumAbweichend or Abgleichsgrund.Saldo)
            && (sortiert.Count == 1 || sortiert[1].Punkte <= bester.Punkte - Abstand))
        {
            sortiert[0] = bester with { Eindeutig = true };
        }

        return sortiert;
    }

    /// <summary>
    /// Earlier lines that <paramref name="zeile"/> may reverse (a returned debit, a payment that came back): the opposite amount,
    /// within 60 days before, and the same other side by IBAN, mandate or name. Closest first.
    /// </summary>
    public static IReadOnlyList<AbgleichZeile> Rueckbuchungen(AbgleichZeile zeile, IReadOnlyList<AbgleichZeile> frueher)
    {
        ArgumentNullException.ThrowIfNull(zeile);
        ArgumentNullException.ThrowIfNull(frueher);
        // A line that itself reverses an earlier one is that one's partner, not this line's: after a debit, its return and a
        // second debit, only the return pairs with the first debit; the second debit is a payment of its own.
        return
        [
            .. Gegenueber(zeile, frueher)
                .Where(andere => !Gegenueber(andere, frueher).Any(davor => davor.Id != zeile.Id))
                .OrderByDescending(andere => andere.Buchungsdatum),
        ];
    }

    private static IEnumerable<AbgleichZeile> Gegenueber(AbgleichZeile zeile, IReadOnlyList<AbgleichZeile> frueher) =>
        frueher.Where(andere => andere.Id != zeile.Id
            && andere.Betrag == -zeile.Betrag
            && andere.Buchungsdatum <= zeile.Buchungsdatum
            && andere.Buchungsdatum.DayNumber >= zeile.Buchungsdatum.DayNumber - 60
            && GleicheGegenseite(zeile.Teile, andere.Teile));

    /// <summary>Whether the partner's name matches the name of the other side of a line, both in comparison form.</summary>
    public static bool NamePasst(string gegenpartei, string partnerName)
    {
        var name = Buchungstext.Vergleichsform(partnerName);
        if (name.Length < 3 || gegenpartei.Length < 3)
        {
            return false;
        }

        // One contains the other, the shorter with at least two words: „netzbetreiber beispiel“ in „netzbetreiber beispiel gmbh“,
        // never a single common word such as „muster“.
        if (gegenpartei == name || (name.Contains(' ', StringComparison.Ordinal) && gegenpartei.Contains(name, StringComparison.Ordinal)) || (gegenpartei.Contains(' ', StringComparison.Ordinal) && name.Contains(gegenpartei, StringComparison.Ordinal)))
        {
            return true;
        }

        // Every significant word of the partner's name in the line: „Muster Netz“ finds „Netzbetreiber Muster GmbH“ not, „Netzbetreiber Muster“ does.
        var woerter = name.Split(' ').Where(wort => wort.Length >= 3 && !Rechtsformen.Contains(wort)).ToList();
        var zeilenWoerter = gegenpartei.Split(' ').ToHashSet(StringComparer.Ordinal);
        return woerter.Count >= 1 && woerter.All(zeilenWoerter.Contains);
    }

    private static readonly HashSet<string> Rechtsformen = new(StringComparer.Ordinal) { "gmbh", "ag", "kg", "og", "eu", "gesbr", "und", "co", "mbh", "the" };

    private static (Begruendung Begruendung, int Punkte)? PartnerGrund(Guid partnerId, IReadOnlyList<ErkannterPartner> partner) =>
        partner.FirstOrDefault(entry => entry.PartnerId == partnerId)?.Quelle switch
        {
            PartnerQuelle.Iban => (new Begruendung(Abgleichsgrund.PartnerIban), 30),
            PartnerQuelle.Regel => (new Begruendung(Abgleichsgrund.PartnerRegel), 30),
            PartnerQuelle.Name => (new Begruendung(Abgleichsgrund.PartnerName), 15),
            _ => null,
        };

    /// <summary>Points for the day of the line against the Buchung; null outside the window.</summary>
    private static (Begruendung Begruendung, int Punkte)? DatumPunkte(DateOnly tag, AbgleichBuchung buchung)
    {
        if (buchung.Zahlungsdatum is { } bezahlt)
        {
            var abstand = Math.Abs(tag.DayNumber - bezahlt.DayNumber);
            return abstand switch
            {
                0 => (new Begruendung(Abgleichsgrund.ZahlungsdatumGleich), 20),
                <= 7 => (new Begruendung(Abgleichsgrund.ZahlungsdatumNahe, Tage: abstand), 10),
                <= 10 => (new Begruendung(Abgleichsgrund.ZahlungsdatumNahe, Tage: abstand), 0),
                _ => null,
            };
        }

        return Belegfenster(tag, buchung);
    }

    /// <summary>
    /// A Buchung paid already, but on a day far from the line's: the day may have been typed by hand. Still a candidate with
    /// the exact amount and its number in the text, or with a partner known by IBAN or rule and the line in the window of
    /// the Beleg – without points for the day, with a reason that names both days, and never eindeutig. Null otherwise.
    /// </summary>
    private static (Begruendung Begruendung, int Punkte)? ZahlungFernAb(AbgleichZeile zeile, AbgleichBuchung buchung, bool beleg, Abgleichsgrund? partner)
    {
        if (buchung.Zahlungsdatum is not { } bezahlt || buchung.Offen != zeile.Betrag)
        {
            return null;
        }

        var sichererPartner = partner is Abgleichsgrund.PartnerIban or Abgleichsgrund.PartnerRegel;
        if (!beleg && !(sichererPartner && Belegfenster(zeile.Buchungsdatum, buchung) is not null))
        {
            return null;
        }

        var tage = Math.Abs(zeile.Buchungsdatum.DayNumber - bezahlt.DayNumber);
        return (new Begruendung(Abgleichsgrund.ZahlungsdatumAbweichend, Tage: tage, Tag: bezahlt, Banktag: zeile.Buchungsdatum), 0);
    }

    /// <summary>Points for the day of the line against the Belegdatum or due day; null outside the window.</summary>
    private static (Begruendung Begruendung, int Punkte)? Belegfenster(DateOnly tag, AbgleichBuchung buchung)
    {
        var bezug = buchung.FaelligAm is { } faellig && faellig > buchung.Belegdatum ? faellig : buchung.Belegdatum;
        var nachBeleg = tag.DayNumber - buchung.Belegdatum.DayNumber;
        var nachBezug = tag.DayNumber - bezug.DayNumber;
        if (nachBeleg < -20 || nachBezug > 120)
        {
            return null;
        }

        var tage = Math.Max(0, Math.Min(Math.Abs(nachBeleg), Math.Abs(nachBezug)));
        return (new Begruendung(Abgleichsgrund.DatumNahe, Tage: tage), tage <= 30 ? 10 : 5);
    }

    /// <summary>
    /// One line paying several Buchungen of one recognised partner: a set of 2 to 6 of its open Buchungen in the window whose
    /// open amounts add up exactly. Among several sets the one naming most Belegnummern in the text, then the one closest
    /// together; when that still leaves several, the proposal says so and is never eindeutig. Only when no set in the
    /// direction of the line fits: the net of Buchungen in both directions (a credit and its reversal), named one by one in
    /// the reasons and never eindeutig.
    /// </summary>
    private static AbgleichKandidat? Sammelzahlung(AbgleichZeile zeile, List<AbgleichBuchung> offen, IReadOnlyList<ErkannterPartner> partner)
    {
        foreach (var erkannt in partner)
        {
            var imFenster = offen
                .Where(buchung => buchung.PartnerId == erkannt.PartnerId && DatumPunkte(zeile.Buchungsdatum, buchung) is not null)
                .OrderBy(buchung => Math.Abs(zeile.Buchungsdatum.DayNumber - buchung.Belegdatum.DayNumber))
                .ToList();
            var gleich = imFenster
                .Where(buchung => Math.Sign(buchung.Offen) == Math.Sign(zeile.Betrag) && Math.Abs(buchung.Offen) < Math.Abs(zeile.Betrag))
                .Take(MaxSammelBuchungen)
                .ToList();
            var treffer = Mengen(gleich, zeile.Betrag, gemischt: false);
            var saldo = false;
            if (treffer.Count == 0)
            {
                treffer = Mengen([.. imFenster.Take(MaxSammelBuchungen)], zeile.Betrag, gemischt: true);
                saldo = true;
            }

            if (treffer.Count == 0)
            {
                continue;
            }

            var bewertet = treffer
                .Select(menge => (Menge: menge, Belege: menge.Count(buchung => Belegnummern.ImText(buchung.Belegnummer, zeile.Text)), Spanne: menge.Max(b => b.Belegdatum.DayNumber) - menge.Min(b => b.Belegdatum.DayNumber)))
                .OrderByDescending(entry => entry.Belege)
                .ThenBy(entry => entry.Spanne)
                .ThenBy(entry => entry.Menge.Count)
                .ToList();
            var beste = bewertet[0];
            var posten = beste.Menge.OrderBy(buchung => buchung.Belegdatum).ThenBy(buchung => buchung.Belegnummer, StringComparer.Ordinal).ToList();
            var gruende = new List<Begruendung> { new(Abgleichsgrund.SummeGleich, beste.Menge.Count.ToString(CultureInfo.InvariantCulture)) };
            var punkte = 50;
            if (saldo)
            {
                gruende.Add(new Begruendung(Abgleichsgrund.Saldo));
                gruende.AddRange(posten.Select(buchung => new Begruendung(Abgleichsgrund.SaldoPosten, buchung.Belegnummer, Betrag: buchung.Offen)));
            }

            if (PartnerGrund(erkannt.PartnerId, partner) is { } p)
            {
                gruende.Add(p.Begruendung);
                punkte += p.Punkte;
            }

            foreach (var buchung in posten.Where(buchung => Belegnummern.ImText(buchung.Belegnummer, zeile.Text)))
            {
                gruende.Add(new Begruendung(Abgleichsgrund.Belegnummer, buchung.Belegnummer));
                punkte += 10;
            }

            if (bewertet.Count > 1 && bewertet[1].Belege == beste.Belege && bewertet[1].Spanne == beste.Spanne)
            {
                gruende.Add(new Begruendung(Abgleichsgrund.MehrereMoeglich));
            }

            return new AbgleichKandidat(
                KandidatArt.Sammelzahlung,
                [.. posten.Select(buchung => new KandidatPosten(buchung.Id, buchung.Offen))],
                punkte,
                gruende,
                false);
        }

        return null;
    }

    /// <summary>
    /// The sets of 2 to <see cref="MaxSammel"/> Buchungen whose open amounts add up to <paramref name="ziel"/>, at most about
    /// 50. <paramref name="gemischt"/>: only sets with both directions in which no two Buchungen cancel each other out (a
    /// Storno and its original never pad a net).
    /// </summary>
    private static List<List<AbgleichBuchung>> Mengen(List<AbgleichBuchung> buchungen, decimal ziel, bool gemischt)
    {
        var treffer = new List<List<AbgleichBuchung>>();
        if (buchungen.Count < 2 || (gemischt && (!buchungen.Any(buchung => buchung.Offen > 0m) || !buchungen.Any(buchung => buchung.Offen < 0m))))
        {
            return treffer;
        }

        // What the Buchungen from an index on can still add at most and at least: a set that cannot reach the target is left early.
        var plus = new decimal[buchungen.Count + 1];
        var minus = new decimal[buchungen.Count + 1];
        for (var index = buchungen.Count - 1; index >= 0; index--)
        {
            plus[index] = plus[index + 1] + Math.Max(0m, buchungen[index].Offen);
            minus[index] = minus[index + 1] + Math.Min(0m, buchungen[index].Offen);
        }

        Suchen(buchungen, 0, [], 0m, ziel, plus, minus, gemischt, treffer);
        return treffer;
    }

    private static void Suchen(List<AbgleichBuchung> buchungen, int ab, List<AbgleichBuchung> gewaehlt, decimal summe, decimal ziel, decimal[] plus, decimal[] minus, bool gemischt, List<List<AbgleichBuchung>> treffer)
    {
        if (gewaehlt.Count >= 2 && summe == ziel)
        {
            if (!gemischt || Gemischt(gewaehlt))
            {
                treffer.Add([.. gewaehlt]);
            }

            return;
        }

        if (gewaehlt.Count == MaxSammel || treffer.Count > 50 || summe + plus[ab] < ziel || summe + minus[ab] > ziel)
        {
            return;
        }

        for (var index = ab; index < buchungen.Count; index++)
        {
            gewaehlt.Add(buchungen[index]);
            Suchen(buchungen, index + 1, gewaehlt, summe + buchungen[index].Offen, ziel, plus, minus, gemischt, treffer);
            gewaehlt.RemoveAt(gewaehlt.Count - 1);
        }
    }

    /// <summary>Both directions in the set, and no two of its Buchungen that cancel each other out.</summary>
    private static bool Gemischt(List<AbgleichBuchung> menge) =>
        menge.Any(buchung => buchung.Offen > 0m)
        && menge.Any(buchung => buchung.Offen < 0m)
        && !menge.Any(eine => menge.Any(andere => !ReferenceEquals(eine, andere) && eine.Offen == -andere.Offen));

    /// <summary>Upper-case letters and digits only.</summary>
    public static string Kompakt(string? text) => string.IsNullOrEmpty(text) ? string.Empty : Buchungstext.Kompakt(text);

    private static bool GleicheGegenseite(BankzeileTeile links, BankzeileTeile rechts)
    {
        if (links.GegenIban is { } iban && rechts.GegenIban is { } andere)
        {
            return iban == andere;
        }

        if (Kompakt(links.Mandat) is { Length: > 0 } mandat && Kompakt(rechts.Mandat) is { Length: > 0 } anderesMandat)
        {
            return mandat == anderesMandat;
        }

        var name = Buchungstext.Vergleichsform(links.Gegenpartei);
        return name.Length >= 3 && name == Buchungstext.Vergleichsform(rechts.Gegenpartei);
    }
}
