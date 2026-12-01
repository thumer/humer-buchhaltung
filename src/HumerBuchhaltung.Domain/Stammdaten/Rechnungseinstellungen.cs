using HumerBuchhaltung.Domain.Rechnungen;

namespace HumerBuchhaltung.Domain.Stammdaten;

/// <summary>
/// The invoice settings as entered. Left out, a value takes its default: numbers „{Jahr}-{Nummer}“ with three digits,
/// payable within 14 days.
/// </summary>
public sealed record RechnungseinstellungenData(
    string? Nummernmuster,
    int? Mindeststellen,
    int? ZahlungszielTage,
    Guid? KategorieId,
    Guid? BankkontoId,
    string? Schlusstext);

/// <summary>
/// How a Mandant writes its invoices: the pattern of its numbers (<see cref="Nummernkreis"/>), the days until an invoice is
/// due, the Kategorie its lines are booked with unless a line says otherwise, the bank account printed for the payment and an
/// optional closing sentence. Exactly one record per Mandant; its key is the Mandant's ID. Changing the pattern changes how
/// later numbers look, never the running number: it continues in the year.
/// </summary>
public sealed class Rechnungseinstellungen : IStammdaten<Rechnungseinstellungen, RechnungseinstellungenData>
{
    public const int StandardZahlungszielTage = 14;
    public const int MaxZahlungszielTage = 365;

    private Rechnungseinstellungen()
    {
    }

    /// <summary>Same value as <see cref="MandantId"/>.</summary>
    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public string Nummernmuster { get; private set; } = Nummernkreis.StandardMuster;

    public int Mindeststellen { get; private set; } = Nummernkreis.StandardMindeststellen;

    public int ZahlungszielTage { get; private set; } = StandardZahlungszielTage;

    public Guid? KategorieId { get; private set; }

    public Guid? BankkontoId { get; private set; }

    public string? Schlusstext { get; private set; }

    public string DisplayLabel => "Rechnungseinstellungen";

    /// <summary>What applies while nothing is stored.</summary>
    public static RechnungseinstellungenData Standard { get; } =
        new(Nummernkreis.StandardMuster, Nummernkreis.StandardMindeststellen, StandardZahlungszielTage, null, null, null);

    public Nummernkreis Nummernkreis => new(Nummernmuster, Mindeststellen);

    public static IReadOnlyList<FieldError> Validate(RechnungseinstellungenData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var errors = new List<FieldError>(Nummernkreis.Pruefen(
            "nummernmuster",
            data.Nummernmuster ?? Nummernkreis.StandardMuster,
            data.Mindeststellen ?? Nummernkreis.StandardMindeststellen));
        var check = new Checker().Optional("schlusstext", data.Schlusstext, Limits.Note);
        if (data.ZahlungszielTage is < 0 or > MaxZahlungszielTage)
        {
            check.Add("zahlungszielTage", FieldErrorCode.OutOfRange);
        }

        errors.AddRange(check.Errors);
        return errors;
    }

    public static IReadOnlyList<Reference> References(RechnungseinstellungenData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var references = new List<Reference>();
        if (data.KategorieId is { } kategorieId)
        {
            references.Add(new Reference("kategorieId", typeof(Kategorie), kategorieId));
        }

        if (data.BankkontoId is { } bankkontoId)
        {
            references.Add(new Reference("bankkontoId", typeof(Bankkonto), bankkontoId));
        }

        return references;
    }

    public static Rechnungseinstellungen Create(Guid id, Guid mandantId, RechnungseinstellungenData data)
    {
        if (id != mandantId)
        {
            throw new ArgumentException("The invoice settings of a Mandant carry the Mandant's ID.", nameof(id));
        }

        var settings = new Rechnungseinstellungen { Id = id, MandantId = mandantId };
        settings.Apply(data);
        return settings;
    }

    public void Apply(RechnungseinstellungenData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Nummernmuster = Checker.Clean(data.Nummernmuster) ?? Nummernkreis.StandardMuster;
        Mindeststellen = data.Mindeststellen ?? Nummernkreis.StandardMindeststellen;
        ZahlungszielTage = data.ZahlungszielTage ?? StandardZahlungszielTage;
        KategorieId = data.KategorieId;
        BankkontoId = data.BankkontoId;
        Schlusstext = Checker.Clean(data.Schlusstext);
    }

    public RechnungseinstellungenData ToData() => new(Nummernmuster, Mindeststellen, ZahlungszielTage, KategorieId, BankkontoId, Schlusstext);
}
