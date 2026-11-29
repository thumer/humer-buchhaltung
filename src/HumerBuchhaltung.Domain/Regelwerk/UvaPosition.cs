namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// A Buchungsposition as the UVA sees it: only positions that belong to the Voranmeldungszeitraum
/// (<see cref="Periodenzuordnung"/>) are handed in. A Storno is a position of its own with negated amounts.
/// </summary>
/// <param name="PositionId">Identifies the position in the derivation of each figure.</param>
/// <param name="Steuerschluessel">The code of the key, for example "VSt20".</param>
/// <param name="Net">Net amount; rounded to cents on the way in.</param>
/// <param name="Umsatzsteuer">Umsatzsteuer as printed on the Beleg; rounded to cents on the way in.</param>
/// <param name="PrivatanteilPercent">Private share of an Ausgabe, 0 to 100; always 0 for an Einnahme.</param>
public sealed record UvaPosition(
    Guid PositionId,
    string Steuerschluessel,
    decimal Net,
    decimal Umsatzsteuer,
    decimal PrivatanteilPercent = 0m);
