namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>Netto plus Umsatzsteuer is Brutto, to the cent, in every Position. The books refuse anything else; this catches what came in around them.</summary>
public sealed class SummePositionRegel() : Pruefregel("SummePosition", "Position geht nicht auf")
{
    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        foreach (var buchung in grundlagen.Buchungen)
        {
            foreach (var position in buchung.Positionen.Where(position => position.Netto + position.Umsatzsteuer != position.Brutto))
            {
                yield return Hinweis(
                    PruefSchwere.Fehler,
                    $"{grundlagen.Bezeichnung(buchung)}{PositionText(buchung, position)}: {PruefText.Euro(position.Netto)} netto und {PruefText.Euro(position.Umsatzsteuer)} Umsatzsteuer ergeben nicht die {PruefText.Euro(position.Brutto)} brutto. Bitte die Beträge laut Beleg korrigieren.",
                    [grundlagen.Verweis(buchung)],
                    PositionZusatz(position));
            }
        }
    }
}

/// <summary>
/// The Umsatzsteuer printed on the Beleg counts; the one calculated from the net amount and the rate of the key is a check.
/// A difference above <see cref="ToleranzEuro"/> and <see cref="ToleranzProzent"/> of the calculated tax points to a wrong
/// key (10 % instead of 20 %), a missing tax or a typo.
/// </summary>
/// <remarks>
/// Both bounds must be exceeded: an invoice rounds its tax once per rate, a Position entered on its own may therefore be a
/// few cents off (AGENTS.md: the Beleg is maßgeblich); on large amounts one per cent still leaves room for that.
/// </remarks>
public sealed class UmsatzsteuerRechnerischRegel() : Pruefregel("UmsatzsteuerRechnerisch", "Umsatzsteuer passt nicht zum Satz")
{
    public const decimal ToleranzEuro = 0.05m;

    public const decimal ToleranzProzent = 1m;

    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        foreach (var buchung in grundlagen.Buchungen.Where(buchung => !buchung.IstStorno))
        {
            if (RegelwerkVon(buchung.Stichtag) is not { } regelwerk)
            {
                continue;
            }

            foreach (var position in buchung.Positionen)
            {
                if (!regelwerk.TryGetSteuerschluessel(position.Steuerschluessel, out var key) || key.RatePercent == 0m)
                {
                    continue;
                }

                var rechnerisch = key.CalculateUmsatzsteuer(position.Netto);
                var differenz = Math.Abs(position.Umsatzsteuer - rechnerisch);
                if (differenz <= ToleranzEuro || differenz <= Math.Abs(rechnerisch) * ToleranzProzent / 100m)
                {
                    continue;
                }

                yield return Hinweis(
                    PruefSchwere.BitteAnsehen,
                    $"{grundlagen.Bezeichnung(buchung)}{PositionText(buchung, position)}: Umsatzsteuer {PruefText.Euro(position.Umsatzsteuer)}, mit „{key.Label}“ wären es auf {PruefText.Euro(position.Netto)} netto {PruefText.Euro(rechnerisch)}. Bitte Betrag und Steuerschlüssel mit dem Beleg vergleichen; maßgeblich ist der Betrag laut Beleg.",
                    [grundlagen.Verweis(buchung)],
                    PositionZusatz(position));
            }
        }
    }
}

/// <summary>
/// A reported period whose figures from today's Buchungen differ from what was reported (<c>UvaVergleich</c>, calculated by the
/// UVA): something was entered, changed or deleted in it since. No error – Buchungen stay changeable until the year is closed
/// (docs/AENDERN-STATT-STORNO.md); a Berichtigung or the annual declaration settles the difference.
/// </summary>
public sealed class UvaAbweichungRegel() : Pruefregel("UvaAbweichung", "Unterschied zur gemeldeten UVA")
{
    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        foreach (var zeitraum in grundlagen.UvaAbweichungen.Where(zeitraum => zeitraum.Kennzahlen.Count > 0))
        {
            var kennzahlen = string.Join("; ", zeitraum.Kennzahlen.Take(3).Select(kennzahl => $"Kennzahl {kennzahl.Kennzahl}: gemeldet {PruefText.Euro(kennzahl.Gemeldet)}, laut Büchern {PruefText.Euro(kennzahl.Heute)}"));
            var mehr = zeitraum.Kennzahlen.Count > 3 ? " und weitere" : string.Empty;
            yield return Hinweis(
                PruefSchwere.Hinweis,
                $"Die Bücher für {zeitraum.Bezeichnung} weichen von der Meldung ab ({kennzahlen}{mehr}). Das ist kein Fehler: Die Seite UVA zeigt, welche Buchungen seither dazugekommen oder geändert sind. Eine Berichtigung meldet den Unterschied, sonst gleicht ihn die Jahreserklärung aus.",
                [new PruefVerweis(PruefVerweisArt.UvaZeitraum, zeitraum.Kennung, zeitraum.Bezeichnung)],
                standZusatz: string.Join(';', zeitraum.Kennzahlen.Select(kennzahl => Inv($"{kennzahl.Kennzahl}:{kennzahl.Gemeldet}:{kennzahl.Heute}"))));
        }
    }
}
