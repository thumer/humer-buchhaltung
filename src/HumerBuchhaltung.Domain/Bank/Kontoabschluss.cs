namespace HumerBuchhaltung.Domain.Bank;

/// <summary>What the bank books on its own account, without a document of a partner.</summary>
public enum KontoabschlussArt
{
    /// <summary>Kontoführung, Spesen, Entgelte and fees of the account.</summary>
    Spesen,

    /// <summary>Interest the account earned (Habenzinsen).</summary>
    Habenzinsen,

    /// <summary>Interest the account costs (Sollzinsen, Überziehungszinsen).</summary>
    Sollzinsen,

    /// <summary>Kapitalertragsteuer the bank keeps back on interest (KESt).</summary>
    Kapitalertragsteuer,
}

/// <summary>
/// Recognises the everyday lines a bank writes on its own (Raiffeisen „Mein ELBA“ writes them with only a
/// „Zahlungsreferenz:“, such as „Kontoführung November 2026“, „Habenzinsen“ or „KESt“): account fees, interest and the
/// Kapitalertragsteuer on interest. A line that names another side (an IBAN or a payer or payee) is never one. Only the
/// recognition: what to propose for it, and whether, stays with the proposer and a person.
/// </summary>
public static class Kontoabschluss
{
    /// <summary>The line of the Einnahmen-Ausgaben-Rechnung that takes bank fees and interest paid (by its stable code).</summary>
    public const string AuswertungszeileGebuehren = "VersicherungenGebuehrenZinsen";

    private static readonly string[] Steuer = ["kest", "kapitalertragsteuer", "kapitalertragssteuer"];
    private static readonly string[] Zinsen = ["zinsen", "zins", "zinsertrag"];
    private static readonly string[] Spesen = ["spesen", "kontofuehrung", "entgelt", "gebuehr", "kontopaket"];

    /// <summary>What the bank wrote here, or null for a line that is no such line.</summary>
    public static KontoabschlussArt? Erkennen(AbgleichZeile zeile)
    {
        ArgumentNullException.ThrowIfNull(zeile);
        if (zeile.Betrag == 0m || zeile.Teile.GegenIban is not null || zeile.Teile.Gegenpartei is not null)
        {
            return null;
        }

        var woerter = Buchungstext.Vergleichsform(zeile.Text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (woerter.Any(wort => Steuer.Any(teil => wort.StartsWith(teil, StringComparison.Ordinal))))
        {
            return KontoabschlussArt.Kapitalertragsteuer;
        }

        // „Habenzinsen“, „Sollzinsen“, „Überziehungszinsen“: the word ends in it; the sign says which way.
        if (woerter.Any(wort => Zinsen.Any(teil => wort.EndsWith(teil, StringComparison.Ordinal))))
        {
            return zeile.Betrag > 0m ? KontoabschlussArt.Habenzinsen : KontoabschlussArt.Sollzinsen;
        }

        // „Kontoführungsentgelt“, „Spesen“, „Kartenentgelt“: a fee goes out.
        return zeile.Betrag < 0m && woerter.Any(wort => Spesen.Any(teil => wort.Contains(teil, StringComparison.Ordinal)))
            ? KontoabschlussArt.Spesen
            : null;
    }

    /// <summary>
    /// The partner that is the bank keeping the account: the one partner whose name matches <see cref="AbgleichZeile.Bankname"/>.
    /// Null without a bank name, or when no partner or more than one matches.
    /// </summary>
    public static Guid? Bank(AbgleichZeile zeile, IReadOnlyList<AbgleichPartner> partner)
    {
        ArgumentNullException.ThrowIfNull(zeile);
        ArgumentNullException.ThrowIfNull(partner);
        var bank = Buchungstext.Vergleichsform(zeile.Bankname);
        if (bank.Length == 0)
        {
            return null;
        }

        var passend = partner.Where(entry => Bankabgleich.NamePasst(bank, entry.Name)).Take(2).ToList();
        return passend.Count == 1 ? passend[0].Id : null;
    }
}
