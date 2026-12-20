using HumerBuchhaltung.Application.Bank;
using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Infrastructure.Bank;

/// <summary>
/// The proposer of the fixed rules: candidates among the Buchungen (<see cref="Bankabgleich"/>), the line a returned payment
/// reverses, a learned rule's „no business transaction“, and otherwise a new Buchung with the partner recognised.
/// </summary>
internal sealed class RegelVorschlaggeber : IBankVorschlaggeber
{
    public const string Name = "Regel";

    public string Quelle => Name;

    public Task<IReadOnlyDictionary<Guid, IReadOnlyList<BankVorschlag>>> VorschlagenAsync(
        IReadOnlyList<AbgleichZeile> zeilen,
        BankVorschlagGrundlagen grundlagen,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(zeilen);
        ArgumentNullException.ThrowIfNull(grundlagen);
        var frei = grundlagen.Zeilen.Where(zeile => !grundlagen.Gepaart.Contains(zeile.Id)).ToList();
        var ergebnis = new Dictionary<Guid, IReadOnlyList<BankVorschlag>>();
        foreach (var zeile in zeilen)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ergebnis[zeile.Id] = Vorschlaege(zeile, grundlagen, frei);
        }

        return Task.FromResult<IReadOnlyDictionary<Guid, IReadOnlyList<BankVorschlag>>>(ergebnis);
    }

    private static List<BankVorschlag> Vorschlaege(AbgleichZeile zeile, BankVorschlagGrundlagen grundlagen, List<AbgleichZeile> frei)
    {
        var partner = Bankabgleich.PartnerErkennen(zeile.Teile, grundlagen.Partner, grundlagen.Regeln);
        var vorschlaege = Bankabgleich.Kandidaten(zeile, grundlagen.Buchungen, partner)
            .Select(kandidat => new BankVorschlag(
                kandidat.Art switch
                {
                    KandidatArt.Sammelzahlung => BankVorschlagArt.Sammelzahlung,
                    KandidatArt.Teilzahlung => BankVorschlagArt.Teilzahlung,
                    _ => BankVorschlagArt.Zuordnung,
                },
                kandidat.Punkte,
                kandidat.Eindeutig,
                kandidat.Posten,
                kandidat.Gruende))
            .ToList();

        if (Bankabgleich.Rueckbuchungen(zeile, frei).FirstOrDefault() is { } gegen)
        {
            vorschlaege.Add(new BankVorschlag(BankVorschlagArt.Rueckbuchung, 70, false, [], [new Begruendung(Abgleichsgrund.Gegenbuchung)], RueckbuchungZuId: gegen.Id));
        }

        if (grundlagen.Regeln.FirstOrDefault(regel => regel.Ergebnis == BankregelErgebnis.KeinGeschaeftsfall && regel.Passt(zeile.Teile)) is { Grund: { } grund })
        {
            vorschlaege.Add(new BankVorschlag(BankVorschlagArt.KeinGeschaeftsfall, 60, false, [], [new Begruendung(Abgleichsgrund.RegelKeinGeschaeftsfall)], Grund: grund));
        }

        // Without a Buchung of exactly this amount: a new one, with what the rules know of the other side. A line the bank
        // writes on its own (a fee, interest, KESt) says so, and its partner is the bank that keeps the account.
        if (!vorschlaege.Any(vorschlag => vorschlag.Art is BankVorschlagArt.Zuordnung or BankVorschlagArt.Sammelzahlung or BankVorschlagArt.KeinGeschaeftsfall or BankVorschlagArt.Rueckbuchung))
        {
            var regel = grundlagen.Regeln.FirstOrDefault(entry => entry.Ergebnis == BankregelErgebnis.Partner && entry.Passt(zeile.Teile));
            var erkannt = partner.FirstOrDefault();
            var gruende = new List<Begruendung>();
            var punkte = erkannt is null ? 10 : 20;
            var kontoabschluss = Kontoabschluss.Erkennen(zeile);
            var bank = kontoabschluss is null || erkannt is not null ? null : Kontoabschluss.Bank(zeile, grundlagen.Partner);
            if (kontoabschluss is { } art)
            {
                gruende.Add(new Begruendung(Abgleichsgrund.Kontoabschluss, art.ToString()));
                punkte = 30;
            }

            if (erkannt is not null)
            {
                gruende.Add(new Begruendung(erkannt.Quelle switch
                {
                    PartnerQuelle.Iban => Abgleichsgrund.PartnerIban,
                    PartnerQuelle.Regel => Abgleichsgrund.PartnerRegel,
                    _ => Abgleichsgrund.PartnerName,
                }));
            }
            else if (bank is not null)
            {
                gruende.Add(new Begruendung(Abgleichsgrund.PartnerBank));
            }

            vorschlaege.Add(new BankVorschlag(
                BankVorschlagArt.NeueBuchung,
                punkte,
                false,
                [],
                gruende,
                PartnerId: regel?.GeschaeftspartnerId ?? erkannt?.PartnerId ?? bank,
                KategorieId: regel?.KategorieId,
                BuchungArt: regel?.Art ?? (zeile.Betrag > 0 ? BuchungArt.Einnahme : BuchungArt.Ausgabe),
                Kontoabschluss: kontoabschluss));
        }

        return [.. vorschlaege.OrderByDescending(vorschlag => vorschlag.Punkte)];
    }
}
