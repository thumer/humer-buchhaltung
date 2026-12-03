namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>The part of the application a provisional point of a rule set concerns, so that it is said where it matters.</summary>
public enum RegelwerkBereich
{
    /// <summary>The Umsatzsteuervoranmeldung: Steuerschlüssel, the form and its Kennzahlen.</summary>
    Uva,

    /// <summary>The Einnahmen-Ausgaben-Rechnung: its lines, the Grundfreibetrag, the limit for geringwertige Wirtschaftsgüter.</summary>
    EinnahmenAusgaben,

    /// <summary>The Fahrtenliste: Kilometergeld and the yearly limit of kilometres.</summary>
    Fahrten,

    /// <summary>The Anlagenverzeichnis: the rules of depreciation.</summary>
    Anlagen,

    /// <summary>The limits of the exemption from the GSVG pension and health insurance (§ 4 Abs. 1 Z 7 GSVG).</summary>
    Sozialversicherung,

    /// <summary>The Arbeitnehmerveranlagung: the lines and Kennzahlen of the form L 1 and its rules.</summary>
    Veranlagung,
}

/// <summary>
/// A value of a rule set that is carried forward from the year before because what applies to the year was not yet published
/// when the rule set was built (for example the form U 30 of the year). <see cref="Text"/> is the German sentence the
/// application shows where it matters, calm and without alarm; it names what is missing and what is used instead. A rule
/// set whose values are all enacted and checked has none.
/// </summary>
public sealed record VorlaeufigerPunkt(RegelwerkBereich Bereich, string Text);
