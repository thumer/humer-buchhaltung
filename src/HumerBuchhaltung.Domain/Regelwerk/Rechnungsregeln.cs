using HumerBuchhaltung.Domain.Money;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// What a year says about outgoing invoices (§ 11 UStG 1994) and about the Kleinunternehmerregelung (§ 6 Abs. 1 Z 27 UStG
/// 1994). Every amount is gross (Entgelt plus Umsatzsteuer), as the law reads it.
/// </summary>
/// <param name="Kleinbetragsgrenze">
/// Up to this gross amount an invoice may leave out the recipient, the number and the UID and state Entgelt and tax in one
/// sum (Kleinbetragsrechnung, § 11 Abs. 6 UStG; 400 € since 1 March 2014, UStR 2000 Rz 1625).
/// </param>
/// <param name="EmpfaengerUidAb">
/// Above this gross amount an invoice of an issuer in Austria to another Unternehmer for its business names the UID of the
/// recipient (§ 11 Abs. 1 Z 3 lit. b UStG; 10.000 €, UStR 2000 Rz 1554: the Gesamtbetrag including Umsatzsteuer).
/// </param>
/// <param name="Kleinunternehmer">
/// The Kleinunternehmerregelung of the year; null where the application does not model it. That is 2024: the limit was
/// 35.000 € net, counted as if the turnovers were taxable, exceeding it once by up to 15 % within five calendar years did not
/// matter, and exceeding it otherwise made the whole year taxable in retrospect (§ 6 Abs. 1 Z 27 UStG in the versions of
/// BGBl. I Nr. 110/2023 and 113/2024). Neither the net amount nor the five years fit <see cref="Kleinunternehmerregel"/>, which
/// counts gross turnovers by the day. Without it no Kleinunternehmer counter is shown for the year and an invoice of a
/// Kleinunternehmer dated in it is refused.
/// </param>
public sealed record Rechnungsregeln(decimal Kleinbetragsgrenze, decimal EmpfaengerUidAb, Kleinunternehmerregel? Kleinunternehmer)
{
    /// <summary>Whether an invoice of <paramref name="brutto"/> is a Kleinbetragsrechnung: not above the limit (and not negative).</summary>
    public bool IstKleinbetrag(decimal brutto) => brutto <= Kleinbetragsgrenze;

    /// <summary>Whether an invoice of <paramref name="brutto"/> has to name the recipient's UID: strictly above the limit.</summary>
    public bool BrauchtEmpfaengerUid(decimal brutto) => brutto > EmpfaengerUidAb;
}

/// <summary>Where the turnover of a year stands against the Kleinunternehmer limit.</summary>
public enum KleinunternehmerStufe
{
    /// <summary>Well below the limit.</summary>
    ImRahmen,

    /// <summary>At or above <see cref="Kleinunternehmerregel.NaehertSichAbProzent"/> of the limit, not above it.</summary>
    NaehertSich,

    /// <summary>Above the limit: see <see cref="KleinunternehmerFolge"/> for what follows.</summary>
    Ueberschritten,
}

/// <summary>What exceeding the limit means, by how far it is exceeded (UStR 2000 Rz 996).</summary>
public enum KleinunternehmerFolge
{
    /// <summary>Not exceeded: the exemption applies.</summary>
    Keine,

    /// <summary>
    /// Exceeded by at most the tolerance: the exemption still applies to the end of the year, but not in the next year,
    /// because the turnover of the previous year was above the limit.
    /// </summary>
    EndetMitJahresende,

    /// <summary>
    /// Exceeded by more than the tolerance: the exemption ends at once, from the turnover that crosses the tolerance on;
    /// earlier turnovers of the year stay exempt.
    /// </summary>
    EndetSofort,
}

/// <summary>
/// The Kleinunternehmerregelung of a year (§ 6 Abs. 1 Z 27 UStG 1994 in the version from 1 January 2025; UStR 2000 Rz 994–999):
/// <list type="bullet">
/// <item>Exempt is whoever did not exceed <see cref="Umsatzgrenze"/> in the previous calendar year and has not exceeded it in
/// the current one so far. Since 2025 the limit is gross: the turnovers count without taking out a notional Umsatzsteuer
/// (Rz 995; until 2024 it was 35.000 € net).</item>
/// <item>Exceeding the limit by at most <see cref="ToleranzProzent"/> keeps the exemption to the end of the year; more ends it
/// at once (Rz 996).</item>
/// <item>The turnovers count by the day they are performed (Ausführung, Rz 995), not by the day they are paid. Left out are
/// Hilfsgeschäfte including the sale of the business, certain exempt turnovers and reverse-charge acquisitions (Rz 995);
/// the application cannot tell a Hilfsgeschäft apart and says so beside the counter.</item>
/// </list>
/// </summary>
/// <param name="Umsatzgrenze">The limit, gross.</param>
/// <param name="ToleranzProzent">How far the limit may be exceeded before the exemption ends at once.</param>
/// <param name="NaehertSichAbProzent">
/// From what share of the limit the counter warns. Not a legal figure: the application's own choice, so that there is time
/// to talk to the tax adviser before the limit is reached.
/// </param>
/// <param name="Befreiungshinweis">
/// The note an invoice without Umsatzsteuer carries (§ 11 Abs. 1 Z 3 lit. e UStG asks for a note that an exemption applies;
/// the wording is not prescribed, UStR 2000 Rz 1546). It names the provision so that the reader sees why no tax is shown.
/// </param>
public sealed record Kleinunternehmerregel(decimal Umsatzgrenze, decimal ToleranzProzent, decimal NaehertSichAbProzent, string Befreiungshinweis)
{
    /// <summary>The limit plus the tolerance: above it the exemption ends at once.</summary>
    public decimal Toleranzgrenze => MoneyRounding.ToCents(Umsatzgrenze * (100m + ToleranzProzent) / 100m);

    /// <summary>From here on the counter says that the turnover approaches the limit.</summary>
    public decimal Warngrenze => MoneyRounding.ToCents(Umsatzgrenze * NaehertSichAbProzent / 100m);

    public KleinunternehmerStufe Stufe(decimal umsatz) =>
        umsatz > Umsatzgrenze ? KleinunternehmerStufe.Ueberschritten
        : umsatz >= Warngrenze ? KleinunternehmerStufe.NaehertSich
        : KleinunternehmerStufe.ImRahmen;

    public KleinunternehmerFolge Folge(decimal umsatz) =>
        umsatz > Toleranzgrenze ? KleinunternehmerFolge.EndetSofort
        : umsatz > Umsatzgrenze ? KleinunternehmerFolge.EndetMitJahresende
        : KleinunternehmerFolge.Keine;
}
