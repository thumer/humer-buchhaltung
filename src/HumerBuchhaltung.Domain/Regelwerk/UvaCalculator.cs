using HumerBuchhaltung.Domain.Money;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// From positions to the figures of the U 30. Every position is rounded to cents on its own; each
/// figure is the sum of the rounded amounts its positions add, and Kennzahl 095 is the sum of what
/// each position adds to Umsatzsteuer minus Vorsteuer. A position of a Storno whose original was booked in another year
/// is read with the key of that year (<see cref="UvaPosition.SchluesselJahr"/>); its Kennzahlen must exist in this form.
/// A negative total of a Kennzahl is reported by <see cref="NegativeBetraege"/>.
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
                if (position.OhneVorsteuerabzug && zuordnung.Quelle is UvaQuelle.AbziehbareVorsteuer or UvaQuelle.AbziehbareErwerbsteuer)
                {
                    // No right to deduct: the Vorsteuer is part of the expense, never of the UVA.
                    continue;
                }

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

        return new UvaAuswertung(regelwerk.Jahr, NegativeBetraege.Anwenden(values), UvaErgebnis.FromKennzahl095(Sum(result)));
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
