using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>
/// The same partner entered twice (T4d): two Geschäftspartner whose names are the same or nearly so
/// (<see cref="PartnerNamen.FastGleich"/>), or that share a UID or an IBAN. Then Buchungen of one firm are split over two
/// partners, and what is usual for it (Steuerschlüssel, amounts, duplicates) is not seen. Master data: only in the run of a year.
/// </summary>
public sealed class PartnerAehnlichRegel() : Pruefregel("PartnerAehnlich", "Partner doppelt angelegt?")
{
    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        if (!grundlagen.Umfang.GanzesJahr)
        {
            yield break;
        }

        var partner = grundlagen.Partner.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ThenBy(entry => entry.Id).ToList();
        for (var i = 0; i < partner.Count; i++)
        {
            for (var j = i + 1; j < partner.Count; j++)
            {
                var (a, b) = (partner[i], partner[j]);
                var gruende = new List<string>();
                if (PartnerNamen.FastGleich(a.Name, b.Name))
                {
                    gruende.Add("heißen fast gleich");
                }

                if (Checker.Compact(a.Uid) is { } uid && uid == Checker.Compact(b.Uid))
                {
                    gruende.Add($"haben dieselbe UID-Nummer {uid}");
                }

                if (a.IbanListe.Intersect(b.IbanListe, StringComparer.Ordinal).FirstOrDefault() is { } iban)
                {
                    gruende.Add($"haben dieselbe IBAN {iban}");
                }

                if (gruende.Count == 0)
                {
                    continue;
                }

                yield return Hinweis(
                    PruefSchwere.BitteAnsehen,
                    $"Die Geschäftspartner „{a.Name}“ und „{b.Name}“ {string.Join(" und ", gruende)}. Ist es derselbe Partner zweimal? Dann die Buchungen auf einen umstellen und den anderen nicht mehr verwenden; sonst als bewusst so vermerken.",
                    [grundlagen.Verweis(a), grundlagen.Verweis(b)]);
            }
        }
    }
}

/// <summary>
/// The partner on the Beleg is not the one booked (T4d): the Belegerkennung found another Geschäftspartner on a Beleg of the
/// Buchung (bitte ansehen), or read a name that matches none and differs from the booked partner – clearly (bitte ansehen) or
/// only in its spelling (a hint: the partner may be known under that name on its documents).
/// </summary>
public sealed class PartnerBelegRegel() : Pruefregel("PartnerBeleg", "Partner auf dem Beleg weicht ab")
{
    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        var erkennungen = grundlagen.Erkennungen.ToDictionary(erkennung => erkennung.BelegId);
        var buchungen = grundlagen.Buchungen.Where(buchung => !buchung.IstStorno).ToDictionary(buchung => buchung.Id);
        foreach (var beleg in grundlagen.Belege.Where(beleg => beleg.BuchungId is not null))
        {
            if (!buchungen.TryGetValue(beleg.BuchungId!.Value, out var buchung) || !erkennungen.TryGetValue(beleg.Id, out var erkennung))
            {
                continue;
            }

            var gebucht = grundlagen.PartnerVon(buchung.GeschaeftspartnerId);
            var gebuchtName = gebucht?.Name ?? grundlagen.PartnerName(buchung.GeschaeftspartnerId);
            if (erkennung.ErkannterPartnerId is { } erkannt)
            {
                if (erkannt == buchung.GeschaeftspartnerId)
                {
                    continue;
                }

                var anderer = grundlagen.PartnerVon(erkannt);
                List<PruefVerweis> verweise = [grundlagen.Verweis(buchung), grundlagen.Verweis(beleg)];
                if (anderer is not null)
                {
                    verweise.Add(grundlagen.Verweis(anderer));
                }

                yield return Hinweis(
                    PruefSchwere.BitteAnsehen,
                    $"Auf dem Beleg „{beleg.Bezeichnung}“ hat die Erkennung „{anderer?.Name ?? "einen anderen Geschäftspartner"}“ gefunden, gebucht ist {grundlagen.Bezeichnung(buchung)}. Gehört der Beleg zu dieser Buchung, und stimmt der Partner?",
                    verweise,
                    standZusatz: erkannt.ToString());
                continue;
            }

            if (Name(erkennung.GelesenerPartner) is not { } gelesen || PartnerNamen.Normalisiert(gelesen) == PartnerNamen.Normalisiert(gebuchtName))
            {
                continue;
            }

            // Only another spelling, or the short name against the full one („Probe“ and „Elektro Probe GmbH“): a hint.
            var fast = PartnerNamen.FastGleich(gelesen, gebuchtName) || PartnerNamen.EinerImAnderen(gelesen, gebuchtName);
            yield return Hinweis(
                fast ? PruefSchwere.Hinweis : PruefSchwere.BitteAnsehen,
                fast
                    ? $"Auf dem Beleg „{beleg.Bezeichnung}“ steht „{gelesen}“, gebucht ist „{gebuchtName}“ – wohl derselbe Partner, nur anders oder kürzer geschrieben. Heißt der Partner auf seinen Belegen so, kann der Name unter Stammdaten angepasst werden."
                    : $"Auf dem Beleg „{beleg.Bezeichnung}“ steht „{gelesen}“, gebucht ist {grundlagen.Bezeichnung(buchung)}. Gehört der Beleg zu einem anderen Partner, oder ist derselbe Partner unter einem zweiten Namen bekannt?",
                gebucht is null ? [grundlagen.Verweis(buchung), grundlagen.Verweis(beleg)] : [grundlagen.Verweis(buchung), grundlagen.Verweis(beleg), grundlagen.Verweis(gebucht)],
                standZusatz: gelesen);
        }
    }

    /// <summary>The name in what the recognition read („Muster GmbH, UID ATU…“); null when it read only a UID.</summary>
    internal static string? Name(string? gelesen)
    {
        if (string.IsNullOrWhiteSpace(gelesen) || gelesen.StartsWith("UID ", StringComparison.Ordinal))
        {
            return null;
        }

        var ende = gelesen.IndexOf(", UID ", StringComparison.Ordinal);
        var name = (ende < 0 ? gelesen : gelesen[..ende]).Trim();
        return name.Length == 0 ? null : name;
    }
}
