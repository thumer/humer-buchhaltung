using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Buchhaltung;

public enum Rhythmus
{
    Monatlich,
    Quartal,
    Jaehrlich,
}

public sealed record VorlageData(
    string? Bezeichnung,
    BuchungArt? Art,
    Guid? GeschaeftspartnerId,
    Guid? KategorieId,
    string? Steuerschluessel,
    Rhythmus? Rhythmus,
    decimal? ErwartetBrutto,
    Zahlungsweg? Zahlungsweg,
    Guid? TechnischeAnlageId,
    decimal? PrivatanteilProzent,
    DateOnly? ErwartetAb,
    bool IsActive,
    string? Note);

/// <summary>
/// A Buchung that is expected again and again, for example the monthly credit note for the
/// electricity fed in. A missing one is noticed, and a Buchung from the Vorlage needs only amount
/// and date. Entered once and referred to like other master data, so it is handled the same way.
/// </summary>
public sealed class Vorlage : IStammdaten<Vorlage, VorlageData>
{
    private Vorlage()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public string Bezeichnung { get; private set; } = string.Empty;

    public BuchungArt Art { get; private set; }

    public Guid GeschaeftspartnerId { get; private set; }

    public Guid KategorieId { get; private set; }

    /// <summary>The stable code of the tax key (<see cref="SteuerschluesselCode"/>).</summary>
    public string Steuerschluessel { get; private set; } = string.Empty;

    public Rhythmus Rhythmus { get; private set; }

    /// <summary>A Buchung from the Vorlage starts with this gross amount.</summary>
    public decimal ErwartetBrutto { get; private set; }

    public Zahlungsweg Zahlungsweg { get; private set; }

    public Guid? TechnischeAnlageId { get; private set; }

    public decimal? PrivatanteilProzent { get; private set; }

    /// <summary>The first day a Buchung is expected; earlier periods were kept before these books began.</summary>
    public DateOnly ErwartetAb { get; private set; }

    public bool IsActive { get; private set; }

    public string? Note { get; private set; }

    public string DisplayLabel => Bezeichnung;

    public static IReadOnlyList<FieldError> Validate(VorlageData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var check = new Checker()
            .Required("bezeichnung", data.Bezeichnung, Limits.Text)
            .Defined("art", data.Art)
            .Given("geschaeftspartnerId", data.GeschaeftspartnerId)
            .Given("kategorieId", data.KategorieId)
            .Defined("rhythmus", data.Rhythmus)
            .Money("erwartetBrutto", data.ErwartetBrutto, required: true)
            .Defined("zahlungsweg", data.Zahlungsweg)
            .Percent("privatanteilProzent", data.PrivatanteilProzent)
            .Day("erwartetAb", data.ErwartetAb, required: true)
            .Optional("note", data.Note, Limits.Note);

        var code = Checker.Clean(data.Steuerschluessel);
        if (code is null)
        {
            check.Add("steuerschluessel", FieldErrorCode.Required);
        }
        else if (!SteuerschluesselCode.IsWellFormed(code))
        {
            check.Add("steuerschluessel", FieldErrorCode.InvalidValue);
        }
        else if (data.Art is { } art && Enum.IsDefined(art) && !FitsArt(code, art))
        {
            check.Add("steuerschluessel", FieldErrorCode.NotInRegelwerk);
        }

        // A private share reduces an expense and its Vorsteuer; an Einnahme has none.
        if (data.Art == BuchungArt.Einnahme && data.PrivatanteilProzent is > 0)
        {
            check.Add("privatanteilProzent", FieldErrorCode.Inconsistent);
        }

        return check.Errors;
    }

    /// <summary>
    /// Whether some year's rule set has a key with this code for this side (a Vorsteuer key for an
    /// Ausgabe). Codes are stable across years, so a key that a newer year dropped stays acceptable;
    /// whether it exists in the year of a Buchung is checked when the Buchung is made from the Vorlage.
    /// </summary>
    private static bool FitsArt(string code, BuchungArt art)
    {
        var kind = art == BuchungArt.Einnahme ? KategorieKind.Einnahme : KategorieKind.Ausgabe;
        return Regelwerk.Regelwerke.Jahre.Any(jahr =>
            Regelwerk.Regelwerke.ForJahr(jahr).TryGetSteuerschluessel(code, out var key) && key.Kind == kind);
    }

    public static IReadOnlyList<Reference> References(VorlageData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var references = new List<Reference>();
        if (data.GeschaeftspartnerId is { } partnerId)
        {
            references.Add(new Reference("geschaeftspartnerId", typeof(Geschaeftspartner), partnerId));
        }

        if (data.KategorieId is { } kategorieId)
        {
            references.Add(new Reference("kategorieId", typeof(Kategorie), kategorieId));
        }

        if (data.TechnischeAnlageId is { } anlageId)
        {
            references.Add(new Reference("technischeAnlageId", typeof(TechnischeAnlage), anlageId));
        }

        return references;
    }

    public static Vorlage Create(Guid id, Guid mandantId, VorlageData data)
    {
        var vorlage = new Vorlage { Id = id, MandantId = mandantId };
        vorlage.Apply(data);
        return vorlage;
    }

    public void Apply(VorlageData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Bezeichnung = Checker.Clean(data.Bezeichnung) ?? string.Empty;
        Art = data.Art!.Value;
        GeschaeftspartnerId = data.GeschaeftspartnerId!.Value;
        KategorieId = data.KategorieId!.Value;
        Steuerschluessel = Checker.Clean(data.Steuerschluessel)!;
        Rhythmus = data.Rhythmus!.Value;
        ErwartetBrutto = data.ErwartetBrutto!.Value;
        Zahlungsweg = data.Zahlungsweg!.Value;
        TechnischeAnlageId = data.TechnischeAnlageId;
        PrivatanteilProzent = data.PrivatanteilProzent;
        ErwartetAb = data.ErwartetAb!.Value;
        IsActive = data.IsActive;
        Note = Checker.Clean(data.Note);
    }

    public VorlageData ToData() =>
        new(Bezeichnung, Art, GeschaeftspartnerId, KategorieId, Steuerschluessel, Rhythmus, ErwartetBrutto, Zahlungsweg, TechnischeAnlageId, PrivatanteilProzent, ErwartetAb, IsActive, Note);
}
