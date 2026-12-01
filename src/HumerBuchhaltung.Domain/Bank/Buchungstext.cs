using System.Text;
using System.Text.RegularExpressions;

namespace HumerBuchhaltung.Domain.Bank;

/// <summary>
/// The labelled parts of the free text of a bank line, as far as the text names them. <see cref="Vorspann"/> is what stands
/// before the first label („Online Banking vom 12.10 um 09:14“, or in the PDF the name of the other side, which the PDF prints
/// without label); <see cref="Gegenpartei"/> is who paid or was paid.
/// </summary>
public sealed record BankzeileTeile(
    string? Vorspann,
    string? Gegenpartei,
    string? GegenIban,
    string? GegenBic,
    string? Zahlungsreferenz,
    string? Verwendungszweck,
    string? Auftraggeberreferenz,
    string? Mandat,
    string? CreditorId)
{
    public static BankzeileTeile Leer { get; } = new(null, null, null, null, null, null, null, null, null);
}

/// <summary>
/// Splits the text of a line of Raiffeisen „Mein ELBA“ into its labelled parts. The bank writes one text per line in which
/// labels such as „Auftraggeber:“, „Verwendungszweck:“ or „IBAN Zahlungsempfänger:“ introduce the parts; which labels appear
/// depends on the kind of payment. A label is only taken where it starts a word and is followed by a colon and a blank (or
/// the end), so that a colon inside a reference stays part of it. Unknown labels stay part of the value before them.
/// </summary>
public static partial class Buchungstext
{
    /// <summary>The longest text kept of a line; ELBA writes a few hundred characters at most.</summary>
    public const int MaxLength = 2000;

    private enum Teil
    {
        Gegenpartei,
        Iban,
        Bic,
        Zahlungsreferenz,
        Verwendungszweck,
        Auftraggeberreferenz,
        Mandat,
        CreditorId,
    }

    // Longest first: „IBAN Zahlungsempfänger“ must win over „Zahlungsempfänger“, „Auftraggeberreferenz“ over „Auftraggeber“.
    private static readonly (string Label, Teil Teil)[] Labels =
    [
        ("IBAN Zahlungsempfänger", Teil.Iban),
        ("BIC Zahlungsempfänger", Teil.Bic),
        ("IBAN Auftraggeber", Teil.Iban),
        ("BIC Auftraggeber", Teil.Bic),
        ("IBAN Empfänger", Teil.Iban),
        ("BIC Empfänger", Teil.Bic),
        ("Auftraggeberreferenz", Teil.Auftraggeberreferenz),
        ("Zahlungsempfänger", Teil.Gegenpartei),
        ("Empfänger-Kennung", Teil.CreditorId),
        ("Zahlungsreferenz", Teil.Zahlungsreferenz),
        ("Verwendungszweck", Teil.Verwendungszweck),
        ("Auftraggeber", Teil.Gegenpartei),
        ("Empfänger", Teil.Gegenpartei),
        ("Mandat", Teil.Mandat),
    ];

    /// <summary>Collapses every run of blanks, tabs and line breaks into one blank and trims the ends.</summary>
    public static string Normalisieren(string? text) => string.IsNullOrWhiteSpace(text) ? string.Empty : Whitespace().Replace(text, " ").Trim();

    /// <summary>The labelled parts of <paramref name="text"/>; parts the text does not name are null.</summary>
    public static BankzeileTeile Zerlegen(string? text)
    {
        var normalisiert = Normalisieren(text);
        if (normalisiert.Length == 0)
        {
            return BankzeileTeile.Leer;
        }

        var treffer = LabelPattern().Matches(normalisiert);
        var werte = new Dictionary<Teil, string>();
        var vorspann = treffer.Count == 0 ? normalisiert : normalisiert[..treffer[0].Index];
        for (var index = 0; index < treffer.Count; index++)
        {
            var match = treffer[index];
            var start = match.Index + match.Length;
            var ende = index + 1 < treffer.Count ? treffer[index + 1].Index : normalisiert.Length;
            var wert = Wert(normalisiert[start..ende]);
            var teil = Labels.First(label => label.Label == match.Groups["label"].Value).Teil;

            // The first value of a part counts; a label repeated later is kept with the value before it.
            if (wert is not null && !werte.ContainsKey(teil))
            {
                werte[teil] = wert;
            }
        }

        var iban = werte.GetValueOrDefault(Teil.Iban) is { } rohIban ? Kompakt(rohIban) : null;
        return new BankzeileTeile(
            Wert(vorspann),
            werte.GetValueOrDefault(Teil.Gegenpartei),
            iban,
            werte.GetValueOrDefault(Teil.Bic) is { } bic ? Kompakt(bic) : null,
            werte.GetValueOrDefault(Teil.Zahlungsreferenz),
            werte.GetValueOrDefault(Teil.Verwendungszweck),
            werte.GetValueOrDefault(Teil.Auftraggeberreferenz),
            werte.GetValueOrDefault(Teil.Mandat),
            werte.GetValueOrDefault(Teil.CreditorId));
    }

    /// <summary>
    /// The same, for the text of the PDF list: it prints the name of the other side first and without label. When the text
    /// names an IBAN of a payer or payee but no name, the text before the first label is taken as that name.
    /// </summary>
    public static BankzeileTeile ZerlegenOhneParteiLabel(string? text)
    {
        var teile = Zerlegen(text);
        return teile is { Gegenpartei: null, Vorspann: { } vorspann } && (teile.GegenIban is not null || teile.Mandat is not null)
            ? teile with { Gegenpartei = vorspann, Vorspann = null }
            : teile;
    }

    /// <summary>
    /// Text to compare names and references with: lower case, letters and digits only, umlauts spelled out, single blanks.
    /// „Netzbetreiber Beispiel GmbH“ and „NETZBETREIBER BEISPIEL G.M.B.H.“ come out the same.
    /// </summary>
    public static string Vergleichsform(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        foreach (var zeichen in text.ToLowerInvariant())
        {
            switch (zeichen)
            {
                case 'ä':
                    builder.Append("ae");
                    break;
                case 'ö':
                    builder.Append("oe");
                    break;
                case 'ü':
                    builder.Append("ue");
                    break;
                case 'ß':
                    builder.Append("ss");
                    break;
                case var c when char.IsLetterOrDigit(c):
                    builder.Append(c);
                    break;
                default:
                    builder.Append(' ');
                    break;
            }
        }

        return Normalisieren(builder.ToString());
    }

    /// <summary>Letters and digits only, upper case: „AT61 1904 3002 3457 3201“ → „AT611904300234573201“.</summary>
    public static string Kompakt(string text) => NichtAlphanumerisch().Replace(text, string.Empty).ToUpperInvariant();

    private static string? Wert(string roh)
    {
        var wert = roh.Trim().TrimEnd(',', ';').Trim();
        return wert.Length == 0 ? null : wert;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"[^0-9A-Za-z]")]
    private static partial Regex NichtAlphanumerisch();

    [GeneratedRegex(@"(?<=^|\s)(?<label>IBAN Zahlungsempfänger|BIC Zahlungsempfänger|IBAN Auftraggeber|BIC Auftraggeber|IBAN Empfänger|BIC Empfänger|Auftraggeberreferenz|Zahlungsempfänger|Empfänger-Kennung|Zahlungsreferenz|Verwendungszweck|Auftraggeber|Empfänger|Mandat):(?=\s|$)")]
    private static partial Regex LabelPattern();
}
