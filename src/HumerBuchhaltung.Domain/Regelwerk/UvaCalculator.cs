using HumerBuchhaltung.Domain.Money;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// From positions to the figures of the U 30. Every position is rounded to cents on its own; each
/// figure is the sum of the rounded amounts its positions add, and Kennzahl 095 is the sum of what
/// each position adds to Umsatzsteuer minus Vorsteuer. A position of a Storno whose original was booked in another year
/// is read with the key of that year (<see cref="UvaPosition.SchluesselJahr"/>); its Kennzahlen must exist in this form.
/// <para>
/// <b>A negative Bemessungsgrundlage</b> (<see cref="AufNullSetzen"/>): the Ausfüllhilfe zur Umsatzsteuervoranmeldung (U 30a)
/// für 2026, Version vom 20.08.2025 (https://formulare.bmf.gv.at/service/formulare/inter-Steuern/pdfd/2026/U30a.pdf), says
/// under „Kennzahlen 000, 067 und 090“: „Ergibt sich rechnerisch bei einer Kennzahl eine negative Bemessungsgrundlage, so ist
/// bei dieser Kennzahl der Wert Null einzutragen und der negative Betrag als Berichtigung des Steuerbetrages zu erfassen. Für
/// die Berichtigung von Vorsteuer steht die Kennzahl 067, für die Berichtigung von Umsatzsteuer die Kennzahl 090 zur
/// Verfügung.“ Only that is built: the total of the period counts (Entgeltsänderungen and Stornos net inside a Kennzahl,
/// as the same text says they belong into the Kennzahl), and only Kennzahlen that are a Bemessungsgrundlage. Their tax is an
/// Umsatzsteuer or Erwerbsteuer, so it goes into 090; 067 is not needed. A Vorsteuer Kennzahl (060, 065) has no
/// Bemessungsgrundlage in the form, and the text says nothing about a negative total there: it stays as it is
/// (the screen asks to clarify it). A negative base without tax (000, 001, 021, 070) is reported as zero with nothing to
/// correct; the text does not say where it is netted, so nowhere (an open question). Kennzahl 095 never changes: the tax
/// moves from the column of its Kennzahl into 090, which counts the same way.
/// </para>
/// </summary>
internal static class UvaCalculator
{
    public static UvaAuswertung Calculate(Jahresregelwerk regelwerk, IEnumerable<UvaPosition> positions)
    {
        ArgumentNullException.ThrowIfNull(positions);
        var formular = regelwerk.Uva;
        var amounts = formular.Kennzahlen.ToDictionary(kennzahl => kennzahl.Nummer, _ => new List<UvaPosten>(), StringComparer.Ordinal);
        var taxes = formular.Kennzahlen.ToDictionary(kennzahl => kennzahl.Nummer, _ => new List<UvaPosten>(), StringComparer.Ordinal);
        var result = new List<UvaPosten>();

        foreach (var position in positions)
        {
            ArgumentNullException.ThrowIfNull(position, nameof(positions));
            var key = position.SchluesselJahr is { } jahr && jahr != regelwerk.Jahr
                ? Regelwerke.ForJahr(jahr).GetSteuerschluessel(position.Steuerschluessel)
                : regelwerk.GetSteuerschluessel(position.Steuerschluessel);
            var (net, umsatzsteuer) = Check(key, position);

            var effect = 0m;
            var affectsResult = false;
            foreach (var zuordnung in key.UvaZuordnungen)
            {
                var kennzahl = formular.Get(zuordnung.Kennzahl);
                var amount = zuordnung.Quelle switch
                {
                    UvaQuelle.Net => net,
                    UvaQuelle.Umsatzsteuer => umsatzsteuer,
                    UvaQuelle.AbziehbareVorsteuer => Privatanteil.BusinessShare(umsatzsteuer, position.PrivatanteilPercent),
                    UvaQuelle.Erwerbsteuer => key.CalculateErwerbsteuer(net),
                    UvaQuelle.AbziehbareErwerbsteuer => Privatanteil.BusinessShare(key.CalculateErwerbsteuer(net), position.PrivatanteilPercent),
                    _ => throw new InvalidOperationException($"Unknown UvaQuelle {zuordnung.Quelle}."),
                };

                var inSteuerColumn = kennzahl.HasSteuerColumn && zuordnung.Quelle is UvaQuelle.Umsatzsteuer or UvaQuelle.Erwerbsteuer;
                (inSteuerColumn ? taxes : amounts)[kennzahl.Nummer].Add(new UvaPosten(position.PositionId, amount));

                switch (kennzahl.Role)
                {
                    case UvaKennzahlRole.BemessungsgrundlageMitSteuer when inSteuerColumn:
                    case UvaKennzahlRole.Umsatzsteuer:
                        effect += amount;
                        affectsResult = true;
                        break;
                    case UvaKennzahlRole.Vorsteuer:
                        effect -= amount;
                        affectsResult = true;
                        break;
                    default:
                        break;
                }
            }

            if (affectsResult)
            {
                result.Add(new UvaPosten(position.PositionId, effect));
            }
        }

        amounts[formular.Ergebnis.Nummer] = result;
        var values = formular.Kennzahlen
            .Select(kennzahl => new UvaKennzahlWert(
                kennzahl,
                Sum(amounts[kennzahl.Nummer]),
                kennzahl.HasSteuerColumn ? Sum(taxes[kennzahl.Nummer]) : null,
                amounts[kennzahl.Nummer],
                taxes[kennzahl.Nummer]))
            .ToList();

        return new UvaAuswertung(regelwerk.Jahr, AufNullSetzen(values), UvaErgebnis.FromKennzahl095(Sum(result)));
    }

    /// <summary>
    /// A Bemessungsgrundlage whose total is negative is reported as zero, its tax (if it has a tax column) as a correction in
    /// the Kennzahl with the role <see cref="UvaKennzahlRole.Berichtigung"/> (090), whose items are the tax items moved. The
    /// items of the zeroed Kennzahl stay with it; <see cref="UvaKennzahlWert.RechnerischBetrag"/> keeps what it was. A form
    /// without such a Kennzahl (only built in tests) is left as calculated.
    /// </summary>
    private static List<UvaKennzahlWert> AufNullSetzen(List<UvaKennzahlWert> values)
    {
        var berichtigung = values.FindIndex(wert => wert.Kennzahl.Role == UvaKennzahlRole.Berichtigung);
        if (berichtigung < 0)
        {
            return values;
        }

        var verschoben = new List<UvaPosten>();
        for (var index = 0; index < values.Count; index++)
        {
            var wert = values[index];
            if (wert.Kennzahl.Role is UvaKennzahlRole.Bemessungsgrundlage or UvaKennzahlRole.BemessungsgrundlageMitSteuer && wert.Amount < 0m)
            {
                verschoben.AddRange(wert.SteuerPosten);
                values[index] = wert with
                {
                    Amount = 0m,
                    Steuer = wert.Steuer is null ? null : 0m,
                    RechnerischBetrag = wert.Amount,
                    RechnerischSteuer = wert.Steuer,
                };
            }
        }

        values[berichtigung] = values[berichtigung] with { Amount = Sum(verschoben), Posten = [.. verschoben] };
        return values;
    }

    private static (decimal Net, decimal Umsatzsteuer) Check(Steuerschluessel key, UvaPosition position)
    {
        Privatanteil.Validate(position.PrivatanteilPercent);
        if (key.Kind == KategorieKind.Einnahme && position.PrivatanteilPercent != 0m)
        {
            throw new ArgumentException($"Position {position.PositionId}: a Privatanteil applies to an Ausgabe only, not to {key.Code}.", nameof(position));
        }

        var net = MoneyRounding.ToCents(position.Net);
        var umsatzsteuer = MoneyRounding.ToCents(position.Umsatzsteuer);
        if (key.RatePercent == 0m && umsatzsteuer != 0m)
        {
            // Without this check the tax would silently fall out of every figure.
            throw new ArgumentException($"Position {position.PositionId}: {key.Code} carries no Umsatzsteuer, but the position has {umsatzsteuer}.", nameof(position));
        }

        return (net, umsatzsteuer);
    }

    private static decimal Sum(IEnumerable<UvaPosten> posten) => posten.Sum(entry => entry.Amount);
}
