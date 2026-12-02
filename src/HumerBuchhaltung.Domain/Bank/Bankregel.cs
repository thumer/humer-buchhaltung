using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Bank;

/// <summary>What a learned rule recognises a bank line by.</summary>
public enum BankregelMerkmal
{
    /// <summary>The IBAN of the other side.</summary>
    GegenIban,

    /// <summary>The name of the other side, in <see cref="Buchungstext.Vergleichsform"/>.</summary>
    Gegenpartei,

    /// <summary>For lines without either (bank charges, interest): the payment reference or purpose, in comparison form.</summary>
    Text,
}

/// <summary>What a learned rule proposes for a line it recognises.</summary>
public enum BankregelErgebnis
{
    /// <summary>The partner, and optionally the Kategorie and Art, of a Buchung.</summary>
    Partner,

    /// <summary>No business transaction, with its reason.</summary>
    KeinGeschaeftsfall,
}

/// <summary>
/// A rule learned from a confirmed step on a bank line („Gegen-IBAN X → Partner P, Kategorie K“), proposed for later lines
/// with the same feature. A rule never assigns or books anything itself; it only fills a proposal a person confirms. One
/// rule per feature: learning again replaces it.
/// </summary>
public sealed class Bankregel : IBuchhaltungsdaten
{
    public const int MerkmalMaxLength = 200;

    /// <summary>The comparison form of a text feature is cut here; enough to tell charges, interest and taxes apart.</summary>
    private const int TextMerkmalLength = 60;

    private Bankregel()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public BankregelMerkmal Merkmal { get; private set; }

    /// <summary>The value of the feature, normalised (IBAN without blanks, names and texts in comparison form).</summary>
    public string Wert { get; private set; } = string.Empty;

    public BankregelErgebnis Ergebnis { get; private set; }

    public Guid? GeschaeftspartnerId { get; private set; }

    public Guid? KategorieId { get; private set; }

    public BuchungArt? Art { get; private set; }

    public KeinGeschaeftsfallGrund? Grund { get; private set; }

    public Guid GelerntVon { get; private set; }

    public DateTimeOffset GelerntAm { get; private set; }

    public int Version { get; private set; }

    public string DisplayLabel => $"Bankregel {Merkmal}: {Wert}";

    /// <summary>
    /// The feature a rule learned from a line with <paramref name="teile"/> would recognise: the IBAN of the other side, else
    /// its name, else the reference. Null when the line has none of them (nothing to learn from).
    /// </summary>
    public static (BankregelMerkmal Merkmal, string Wert)? MerkmalVon(BankzeileTeile teile)
    {
        ArgumentNullException.ThrowIfNull(teile);
        if (teile.GegenIban is { Length: >= 15 and <= 34 } iban)
        {
            return (BankregelMerkmal.GegenIban, iban);
        }

        if (Buchungstext.Vergleichsform(teile.Gegenpartei) is { Length: >= 3 } name)
        {
            return (BankregelMerkmal.Gegenpartei, name.Length <= MerkmalMaxLength ? name : name[..MerkmalMaxLength]);
        }

        var text = Buchungstext.Vergleichsform(teile.Zahlungsreferenz ?? teile.Verwendungszweck ?? teile.Vorspann);
        return text.Length >= 3 ? (BankregelMerkmal.Text, text.Length <= TextMerkmalLength ? text : text[..TextMerkmalLength].TrimEnd()) : null;
    }

    /// <summary>Whether the rule recognises a line with <paramref name="teile"/>.</summary>
    public bool Passt(BankzeileTeile teile) => MerkmalVon(teile) is { } merkmal && merkmal.Merkmal == Merkmal && merkmal.Wert == Wert;

    public static Bankregel FuerPartner(Guid id, Guid mandantId, BankregelMerkmal merkmal, string wert, Guid partnerId, Guid? kategorieId, BuchungArt? art, Confirmation durch)
    {
        var regel = Neu(id, mandantId, merkmal, wert, durch);
        regel.SetzePartner(partnerId, kategorieId, art);
        return regel;
    }

    public static Bankregel FuerKeinenGeschaeftsfall(Guid id, Guid mandantId, BankregelMerkmal merkmal, string wert, KeinGeschaeftsfallGrund grund, Confirmation durch)
    {
        var regel = Neu(id, mandantId, merkmal, wert, durch);
        regel.SetzeKeinGeschaeftsfall(grund);
        return regel;
    }

    /// <summary>Learning again for the same feature: the rule now proposes this partner.</summary>
    public void LernePartner(Guid partnerId, Guid? kategorieId, BuchungArt? art, Confirmation durch)
    {
        SetzePartner(partnerId, kategorieId, art);
        Gelernt(durch);
    }

    /// <summary>Learning again for the same feature: the rule now proposes „no business transaction“.</summary>
    public void LerneKeinenGeschaeftsfall(KeinGeschaeftsfallGrund grund, Confirmation durch)
    {
        SetzeKeinGeschaeftsfall(grund);
        Gelernt(durch);
    }

    private static Bankregel Neu(Guid id, Guid mandantId, BankregelMerkmal merkmal, string wert, Confirmation durch)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty || string.IsNullOrWhiteSpace(wert) || wert.Length > MerkmalMaxLength || !Enum.IsDefined(merkmal))
        {
            throw new ArgumentException("A rule names its Mandant and a feature of at most the length kept.", nameof(wert));
        }

        var regel = new Bankregel { Id = id, MandantId = mandantId, Merkmal = merkmal, Wert = wert };
        regel.Gelernt(durch);
        return regel;
    }

    private void SetzePartner(Guid partnerId, Guid? kategorieId, BuchungArt? art)
    {
        if (partnerId == Guid.Empty)
        {
            throw new ArgumentException("A rule for a partner names the partner.", nameof(partnerId));
        }

        Ergebnis = BankregelErgebnis.Partner;
        GeschaeftspartnerId = partnerId;
        KategorieId = kategorieId;
        Art = art;
        Grund = null;
    }

    private void SetzeKeinGeschaeftsfall(KeinGeschaeftsfallGrund grund)
    {
        if (!Enum.IsDefined(grund) || grund == KeinGeschaeftsfallGrund.Rueckbuchung)
        {
            throw new ArgumentException("A returned payment is no rule: it depends on the line it reverses.", nameof(grund));
        }

        Ergebnis = BankregelErgebnis.KeinGeschaeftsfall;
        Grund = grund;
        GeschaeftspartnerId = null;
        KategorieId = null;
        Art = null;
    }

    private void Gelernt(Confirmation durch)
    {
        if (durch.UserId == Guid.Empty)
        {
            throw new ArgumentException("A rule is learned from a person's step.", nameof(durch));
        }

        GelerntVon = durch.UserId;
        GelerntAm = durch.At;
        Version++;
    }
}
