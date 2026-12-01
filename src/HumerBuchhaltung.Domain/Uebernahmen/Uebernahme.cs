using System.Globalization;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Uebernahmen;

/// <summary>
/// One hand-in of a transfer file (S1-11): who handed in which file of which year, when, and the
/// totals the workbooks stated, so that the quarters can be compared with the books later. Never
/// changed after it is stored; a corrected file is a further hand-in.
/// </summary>
public sealed class Uebernahme : IBuchhaltungsdaten
{
    public const int PruefsummeLength = 64;
    public const int WerkzeugMaxLength = 100;

    private Uebernahme()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public int Jahr { get; private set; }

    /// <summary>SHA-256 over what the file says (its rows and totals), hex; tells two hand-ins of the same file apart from a corrected one.</summary>
    public string DateiPruefsumme { get; private set; } = string.Empty;

    /// <summary>The tool and version that wrote the file, as the file says.</summary>
    public string? Werkzeug { get; private set; }

    public Guid EingereichtVon { get; private set; }

    public DateTimeOffset EingereichtAm { get; private set; }

    /// <summary>Rows handed in as new Vorschläge.</summary>
    public int Eingereicht { get; private set; }

    /// <summary>Unconfirmed Vorschläge replaced by their changed row.</summary>
    public int Ersetzt { get; private set; }

    public string DisplayLabel => string.Create(CultureInfo.InvariantCulture, $"Übernahme {Jahr} vom {EingereichtAm:dd.MM.yyyy HH:mm}");

    public static Uebernahme Create(Guid id, Guid mandantId, int jahr, string dateiPruefsumme, string? werkzeug, Confirmation durch, int eingereicht, int ersetzt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dateiPruefsumme);
        ArgumentOutOfRangeException.ThrowIfNotEqual(dateiPruefsumme.Length, PruefsummeLength);
        ArgumentOutOfRangeException.ThrowIfNegative(eingereicht);
        ArgumentOutOfRangeException.ThrowIfNegative(ersetzt);
        return new Uebernahme
        {
            Id = id,
            MandantId = mandantId,
            Jahr = jahr,
            DateiPruefsumme = dateiPruefsumme,
            Werkzeug = werkzeug is { Length: > WerkzeugMaxLength } ? werkzeug[..WerkzeugMaxLength] : werkzeug,
            EingereichtVon = durch.UserId,
            EingereichtAm = durch.At,
            Eingereicht = eingereicht,
            Ersetzt = ersetzt,
        };
    }
}

/// <summary>What a total of a workbook adds up.</summary>
public enum UebernahmeBedeutung
{
    EinnahmenNetto,
    AusgabenNetto,
    Vorsteuer,
}

/// <summary>
/// A total of a workbook as handed in with a <see cref="Uebernahme"/>: the cell and value the
/// workbook states, or (without <see cref="Zelle"/>) the sum of its rows where it states none.
/// </summary>
public sealed class UebernahmeKontrollsumme : IBuchhaltungsdaten
{
    public const int ZelleMaxLength = 60;

    private UebernahmeKontrollsumme()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public Guid UebernahmeId { get; private set; }

    public int Quartal { get; private set; }

    public UebernahmeBedeutung Bedeutung { get; private set; }

    /// <summary>„Tabelle1!D27“; null for the sum of the rows.</summary>
    public string? Zelle { get; private set; }

    public decimal Wert { get; private set; }

    public string DisplayLabel => string.Create(CultureInfo.InvariantCulture, $"Kontrollsumme {Quartal}. Quartal, {Bedeutung}{(Zelle is null ? string.Empty : $", {Zelle}")}");

    public static UebernahmeKontrollsumme Create(Guid id, Guid mandantId, Guid uebernahmeId, int quartal, UebernahmeBedeutung bedeutung, string? zelle, decimal wert)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(quartal, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quartal, 4);
        if (wert != decimal.Round(wert, 2))
        {
            throw new ArgumentOutOfRangeException(nameof(wert), "Totals are whole cents.");
        }

        return new UebernahmeKontrollsumme
        {
            Id = id,
            MandantId = mandantId,
            UebernahmeId = uebernahmeId,
            Quartal = quartal,
            Bedeutung = bedeutung,
            Zelle = zelle is { Length: > ZelleMaxLength } ? zelle[..ZelleMaxLength] : zelle,
            Wert = wert,
        };
    }
}

/// <summary>
/// One row of a workbook that was handed in: its key in the transfer file, the Vorschlag it became
/// and a fingerprint of its content. The same row (year and key) is never handed in twice; a row
/// whose fingerprint changed since is reported, and replaces its Vorschlag only on request and only
/// while that is unconfirmed. <see cref="BuchungId"/> stays when the Vorschlag is rejected (and
/// deleted): the row counts as taken over, and rejected.
/// </summary>
public sealed class UebernahmeZeile : IBuchhaltungsdaten
{
    public const int KeyMaxLength = 100;
    public const int QuelleMaxLength = 100;
    public const int FingerabdruckLength = 64;
    public const int HinweiseMaxLength = 2000;

    private UebernahmeZeile()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public int Jahr { get; private set; }

    /// <summary>The row's key in the transfer file („2026-Q1/Tabelle1/7“).</summary>
    public string Key { get; private set; } = string.Empty;

    /// <summary>The quarter of the workbook the row stands in, which may differ from the period of its date.</summary>
    public int Quartal { get; private set; }

    /// <summary>„Tabelle1!7“.</summary>
    public string Quelle { get; private set; } = string.Empty;

    public Guid BuchungId { get; private set; }

    public BuchungArt Art { get; private set; }

    /// <summary>The row's net amount as handed in, to explain a difference also after its Vorschlag was rejected.</summary>
    public decimal Netto { get; private set; }

    public decimal Umsatzsteuer { get; private set; }

    /// <summary>The hand-in that brought the row first.</summary>
    public Guid UebernahmeId { get; private set; }

    /// <summary>The hand-in that last replaced its Vorschlag, if any.</summary>
    public Guid? ErsetztDurchUebernahmeId { get; private set; }

    public string Fingerabdruck { get; private set; } = string.Empty;

    /// <summary>What a person should look at before confirming, one sentence per line.</summary>
    public string? Hinweise { get; private set; }

    public string DisplayLabel => $"Übernommene Zeile {Key}";

    public IReadOnlyList<string> HinweisListe => Hinweise is null ? [] : Hinweise.Split('\n');

    public static UebernahmeZeile Create(
        Guid id,
        Guid mandantId,
        int jahr,
        string key,
        int quartal,
        string quelle,
        Guid buchungId,
        Guid uebernahmeId,
        BuchungArt art,
        decimal netto,
        decimal umsatzsteuer,
        string fingerabdruck,
        IReadOnlyList<string> hinweise)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(key.Length, KeyMaxLength);
        ArgumentOutOfRangeException.ThrowIfLessThan(quartal, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quartal, 4);
        var zeile = new UebernahmeZeile
        {
            Id = id,
            MandantId = mandantId,
            Jahr = jahr,
            Key = key,
            Quartal = quartal,
            Quelle = Cut(quelle, QuelleMaxLength) ?? string.Empty,
            BuchungId = buchungId,
            UebernahmeId = uebernahmeId,
        };
        zeile.Set(art, netto, umsatzsteuer, fingerabdruck, hinweise);
        return zeile;
    }

    /// <summary>The row came again with other content and replaced its unconfirmed Vorschlag.</summary>
    public void Ersetzen(Guid uebernahmeId, BuchungArt art, decimal netto, decimal umsatzsteuer, string fingerabdruck, IReadOnlyList<string> hinweise)
    {
        ErsetztDurchUebernahmeId = uebernahmeId;
        Set(art, netto, umsatzsteuer, fingerabdruck, hinweise);
    }

    /// <summary>
    /// The same row stands in another place of the workbook now (a row above was deleted or inserted): it is known by
    /// its new key from now on; its Vorschlag or Buchung stays as it is.
    /// </summary>
    public void Verschieben(string key, string quelle, Guid uebernahmeId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(key.Length, KeyMaxLength);
        Key = key;
        Quelle = Cut(quelle, QuelleMaxLength) ?? string.Empty;
        ErsetztDurchUebernahmeId = uebernahmeId;
    }

    /// <summary>The row's Vorschlag was rejected or its Buchung deleted; on explicit wish it was handed in again as a new Vorschlag.</summary>
    public void ErneutUebernommen(Guid buchungId, Guid uebernahmeId, BuchungArt art, decimal netto, decimal umsatzsteuer, string fingerabdruck, IReadOnlyList<string> hinweise)
    {
        BuchungId = buchungId;
        ErsetztDurchUebernahmeId = uebernahmeId;
        Set(art, netto, umsatzsteuer, fingerabdruck, hinweise);
    }

    /// <summary>Only the key, while keys are swapped in two steps (the key is unique per year).</summary>
    public void VorlaeufigerKey() => Key = $"~{Id:N}";

    private void Set(BuchungArt art, decimal netto, decimal umsatzsteuer, string fingerabdruck, IReadOnlyList<string> hinweise)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerabdruck);
        ArgumentOutOfRangeException.ThrowIfNotEqual(fingerabdruck.Length, FingerabdruckLength);
        ArgumentNullException.ThrowIfNull(hinweise);
        Art = art;
        Netto = netto;
        Umsatzsteuer = umsatzsteuer;
        Fingerabdruck = fingerabdruck;
        var text = string.Join('\n', hinweise.Select(hinweis => hinweis.Replace('\n', ' ').Trim()).Where(hinweis => hinweis.Length > 0));
        Hinweise = text.Length == 0 ? null : Cut(text, HinweiseMaxLength);
    }

    private static string? Cut(string? text, int max) => text is { Length: > 0 } value && value.Length > max ? value[..(max - 1)] + "…" : text;
}
