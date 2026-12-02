using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>
/// A Steuerschlüssel that does not fit what is usual with the partner: in the same Kategorie at least
/// <see cref="MindestBuchungen"/> other Buchungen of the partner all have one other key, and the Buchung has no other Position
/// with that key (bitte ansehen); with fewer, the partner's usual key in the master data treats the tax otherwise (with or
/// without Umsatzsteuer, Erwerb, Übergang der Steuerschuld) and none of the others has this key (only a hint). Catches the
/// Übergang der Steuerschuld at a partner where it never occurs, or 10 % where it is always 20 %.
/// </summary>
public sealed class SteuerschluesselPartnerRegel() : Pruefregel("SteuerschluesselPartner", "Steuerschlüssel ungewohnt beim Partner")
{
    /// <summary>Fewer earlier Buchungen say nothing about what is usual.</summary>
    public const int MindestBuchungen = 3;

    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        var vergleich = grundlagen.AlleBuchungen.Where(buchung => buchung.Zaehlt && !buchung.IstVorschlag).ToList();
        foreach (var buchung in grundlagen.Buchungen.Where(buchung => buchung.Zaehlt))
        {
            foreach (var position in buchung.Positionen)
            {
                var frueher = vergleich
                    .Where(andere => andere.Id != buchung.Id && andere.GeschaeftspartnerId == buchung.GeschaeftspartnerId)
                    .SelectMany(andere => andere.Positionen.Where(other => other.KategorieId == position.KategorieId).Select(other => (andere.Id, other.Steuerschluessel)))
                    .ToList();
                var anzahl = frueher.Select(entry => entry.Id).Distinct().Count();
                var schluessel = frueher.Select(entry => entry.Steuerschluessel).Distinct(StringComparer.Ordinal).ToList();
                var kategorie = grundlagen.KategorieVon(position.KategorieId)?.Name ?? "dieser Kategorie";
                var gebucht = SchluesselLabel(position.Steuerschluessel, buchung.Stichtag);

                // A receipt with two rates (food and drinks) carries the usual key in another Position: nothing unusual.
                var gemischt = buchung.Positionen.Any(other => other.Nr != position.Nr && other.KategorieId == position.KategorieId && schluessel.Contains(other.Steuerschluessel));
                if (anzahl >= MindestBuchungen && schluessel.Count == 1 && schluessel[0] != position.Steuerschluessel && !gemischt)
                {
                    yield return Hinweis(
                        PruefSchwere.BitteAnsehen,
                        $"{grundlagen.Bezeichnung(buchung)}{PositionText(buchung, position)}: gebucht mit „{gebucht}“, bei {grundlagen.PartnerName(buchung.GeschaeftspartnerId)} in „{kategorie}“ bisher immer mit „{SchluesselLabel(schluessel[0], buchung.Stichtag)}“ ({PruefText.Anzahl(anzahl, "Buchung", "Buchungen")}). Bitte den Steuerschlüssel mit dem Beleg vergleichen.",
                        [grundlagen.Verweis(buchung)],
                        PositionZusatz(position));
                }
                else if (anzahl < MindestBuchungen
                    && grundlagen.PartnerVon(buchung.GeschaeftspartnerId) is { DefaultSteuerschluessel: { } ueblich } partner
                    && ueblich != position.Steuerschluessel
                    && !schluessel.Contains(position.Steuerschluessel)
                    && AndereBehandlung(ueblich, position.Steuerschluessel, buchung.Stichtag))
                {
                    yield return Hinweis(
                        PruefSchwere.Hinweis,
                        $"{grundlagen.Bezeichnung(buchung)}{PositionText(buchung, position)}: gebucht mit „{gebucht}“, für {partner.Name} ist „{SchluesselLabel(ueblich, buchung.Stichtag)}“ als üblicher Steuerschlüssel hinterlegt. Bitte mit dem Beleg vergleichen.",
                        [grundlagen.Verweis(buchung), grundlagen.Verweis(partner)],
                        PositionZusatz(position));
                }
            }
        }
    }

    /// <summary>
    /// Both keys are for the same side (a partner's usual key for its invoices says nothing about its credit notes) and treat the
    /// tax differently: with or without Umsatzsteuer, an innergemeinschaftlicher Erwerb, in the UVA or not. Another rate alone
    /// (10 % for 20 %) is no finding against the usual key: a restaurant bill has both.
    /// </summary>
    private static bool AndereBehandlung(string links, string rechts, DateOnly tag) =>
        RegelwerkVon(tag) is { } regelwerk
        && regelwerk.TryGetSteuerschluessel(links, out var a)
        && regelwerk.TryGetSteuerschluessel(rechts, out var b)
        && a.Kind == b.Kind
        && (a.RatePercent > 0m, a.IsInnergemeinschaftlicherErwerb, a.UvaZuordnungen.Count > 0) != (b.RatePercent > 0m, b.IsInnergemeinschaftlicherErwerb, b.UvaZuordnungen.Count > 0);
}

/// <summary>
/// A key that does not fit the country of the partner: Austrian Vorsteuer on an invoice of a partner abroad (unless the partner
/// has an Austrian UID and may charge it), or an innergemeinschaftlicher Erwerb from a partner in Austria or outside the EU.
/// </summary>
public sealed class SteuerschluesselAuslandRegel() : Pruefregel("SteuerschluesselAusland", "Steuerschlüssel passt nicht zum Land")
{
    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        foreach (var buchung in grundlagen.Buchungen.Where(buchung => buchung.Zaehlt && buchung.Art == BuchungArt.Ausgabe))
        {
            if (grundlagen.PartnerVon(buchung.GeschaeftspartnerId) is not { } partner || RegelwerkVon(buchung.Stichtag) is not { } regelwerk)
            {
                continue;
            }

            var land = partner.Land.ToUpperInvariant();
            var inland = land == "AT";
            var oesterreichischeUid = partner.Uid?.StartsWith("ATU", StringComparison.OrdinalIgnoreCase) == true;
            foreach (var position in buchung.Positionen)
            {
                if (!regelwerk.TryGetSteuerschluessel(position.Steuerschluessel, out var key))
                {
                    continue;
                }

                string? satz = null;
                if (!inland && !oesterreichischeUid && key.RatePercent > 0m && key.AllowsVorsteuerabzug && !key.IsInnergemeinschaftlicherErwerb)
                {
                    satz = $"{partner.Name} sitzt in {land}, gebucht ist aber „{key.Label}“. Eine ausländische Rechnung trägt in der Regel keine österreichische Umsatzsteuer: aus der EU meist ein innergemeinschaftlicher Erwerb, sonst Übergang der Steuerschuld oder Einfuhr. Bitte mit dem Beleg und der Steuerberatung klären.";
                }
                else if (key.IsInnergemeinschaftlicherErwerb && inland)
                {
                    satz = $"„{key.Label}“ gebucht, {partner.Name} sitzt laut Stammdaten aber in Österreich. Ein innergemeinschaftlicher Erwerb kommt aus einem anderen EU-Land; bitte das Land des Partners oder den Steuerschlüssel prüfen.";
                }
                else if (key.IsInnergemeinschaftlicherErwerb && !EuMitgliedstaaten.IstAndererMitgliedstaat(land))
                {
                    satz = $"„{key.Label}“ gebucht, {partner.Name} sitzt laut Stammdaten aber in {land}, außerhalb der EU. Bitte mit der Steuerberatung klären, wie diese Rechnung zu buchen ist.";
                }

                if (satz is not null)
                {
                    yield return Hinweis(
                        PruefSchwere.BitteAnsehen,
                        $"{grundlagen.Bezeichnung(buchung)}{PositionText(buchung, position)}: {satz}",
                        [grundlagen.Verweis(buchung), grundlagen.Verweis(partner)],
                        PositionZusatz(position));
                }
            }
        }
    }
}

/// <summary>
/// A Kleinunternehmer (by the Steuerprofil on the day of the service, else the Belegdatum) with Umsatzsteuer on an Einnahme.
/// Whoever shows Umsatzsteuer on an invoice owes it (§ 11 Abs. 12 UStG), exemption or not.
/// </summary>
public sealed class KleinunternehmerMitUmsatzsteuerRegel() : Pruefregel("KleinunternehmerMitUmsatzsteuer", "Umsatzsteuer als Kleinunternehmer")
{
    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        foreach (var buchung in grundlagen.Buchungen.Where(buchung => buchung.Zaehlt && buchung.Art == BuchungArt.Einnahme))
        {
            var tag = buchung.Leistungsdatum ?? buchung.Belegdatum;
            if (Steuerprofil.ValidOn(grundlagen.Steuerprofile, tag)?.Umsatzsteuer != UmsatzsteuerStatus.Kleinunternehmer)
            {
                continue;
            }

            var umsatzsteuer = buchung.Positionen.Sum(position => position.Umsatzsteuer);
            if (umsatzsteuer == 0m)
            {
                continue;
            }

            yield return Hinweis(
                PruefSchwere.Fehler,
                $"{grundlagen.Bezeichnung(buchung)}: Am {PruefText.Datum(tag)} ist laut Steuerprofil die Kleinunternehmerregelung anzuwenden, die Einnahme weist aber {PruefText.Euro(umsatzsteuer)} Umsatzsteuer aus. Wer Umsatzsteuer auf der Rechnung ausweist, schuldet sie (§ 11 Abs. 12 UStG). Bitte die Rechnung berichtigen oder das Steuerprofil prüfen.",
                [grundlagen.Verweis(buchung)],
                standZusatz: buchung.Termine);
        }
    }
}
