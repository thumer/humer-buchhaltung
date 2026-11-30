namespace HumerBuchhaltung.Domain.Buchhaltung;

/// <summary>
/// The last recognition of a stored Beleg: when it ran, which service read it, how many pages it
/// read, the Vorschlag it handed in (if the result was complete enough for one) and the prepared
/// result as the application shows it (fields with confidence and place, what was not found, hints).
/// One per Beleg; recognising again replaces it. Kept so that a result paid for per page is not
/// read twice, and so that the Eingang can show beside a Vorschlag what was recognised.
/// </summary>
/// <remarks>
/// <see cref="VorschlagId"/> stays when the Vorschlag is rejected (and deleted), like the row of a
/// takeover; it is no reference the database enforces. <see cref="Ergebnis"/> is JSON written and read
/// only by the application; it is left out of the change log, which records the rest.
/// </remarks>
public sealed class BelegErkennung : IBuchhaltungsdaten
{
    public const int QuelleMaxLength = 100;

    private BelegErkennung()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public Guid BelegId { get; private set; }

    public DateTimeOffset ErkanntAm { get; private set; }

    /// <summary>The service and model that read it, for example „Azure Content Understanding, humerBeleg“.</summary>
    public string Quelle { get; private set; } = string.Empty;

    /// <summary>The pages read, as the service reported them; null when it did not say.</summary>
    public int? Seiten { get; private set; }

    /// <summary>The Vorschlag handed in from this result; null when the result was not complete enough.</summary>
    public Guid? VorschlagId { get; private set; }

    /// <summary>The prepared result as JSON.</summary>
    public string Ergebnis { get; private set; } = "{}";

    public string DisplayLabel => $"Erkennung des Belegs {BelegId}";

    public static BelegErkennung Create(Guid id, Guid mandantId, Guid belegId)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty || belegId == Guid.Empty)
        {
            throw new ArgumentException("A recognition needs its ID, Mandant and Beleg.");
        }

        return new BelegErkennung { Id = id, MandantId = mandantId, BelegId = belegId };
    }

    /// <summary>Records a run; the previous result of this Beleg is replaced.</summary>
    public void Record(DateTimeOffset erkanntAm, string quelle, int? seiten, Guid? vorschlagId, string ergebnis)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(quelle);
        ArgumentException.ThrowIfNullOrWhiteSpace(ergebnis);
        if (seiten is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(seiten));
        }

        ErkanntAm = erkanntAm;
        Quelle = quelle.Length > QuelleMaxLength ? quelle[..QuelleMaxLength] : quelle;
        Seiten = seiten;
        VorschlagId = vorschlagId;
        Ergebnis = ergebnis;
    }
}
