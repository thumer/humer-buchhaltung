using System.Text.RegularExpressions;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Buchhaltung;

/// <summary>
/// What the books know about a stored document (PDF or photo): where the file lies in the
/// document store, what it was called, its size and fingerprint, where it came from and which
/// Buchung it proves. The file itself is never in the database and never changes.
/// </summary>
/// <remarks>
/// <para>
/// A Beleg proves at most one Buchung; a Buchung can have several Belege (invoice and delivery
/// note, several photos of one receipt, a correction letter). So the link lies with the Beleg.
/// Laying a Beleg to a Buchung or taking it off changes no amount and is allowed also for a
/// reported Buchung.
/// </para>
/// <para>
/// The SHA-256 of the content recognises the same file uploaded twice: within a Mandant it is unique.
/// </para>
/// </remarks>
public sealed partial class Beleg : IBuchhaltungsdaten
{
    public const int DocumentIdMaxLength = 100;
    public const int FileNameMaxLength = 255;
    public const int MediaTypeMaxLength = 100;
    public const int Sha256Length = 64;

    private Beleg()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    /// <summary>The name of the file in the document store: an identifier, never the original file name.</summary>
    public string DocumentId { get; private set; } = string.Empty;

    /// <summary>As chosen when uploading, for example "IMG_2041.jpg"; only shown, never used to decide anything.</summary>
    public string? FileName { get; private set; }

    /// <summary>"application/pdf", "image/jpeg", as found by checking the content; decides how the file is shown.</summary>
    public string MediaType { get; private set; } = string.Empty;

    /// <summary>In bytes.</summary>
    public long Size { get; private set; }

    /// <summary>SHA-256 of the content, 64 lowercase hexadecimal digits.</summary>
    public string Sha256 { get; private set; } = string.Empty;

    public Herkunft Herkunft { get; private set; }

    /// <summary>Who or what delivered it beyond its <see cref="Herkunft"/>, for example an assistant; null for people.</summary>
    public string? Urheber { get; private set; }

    public DateTimeOffset EingegangenAm { get; private set; }

    /// <summary>The Buchung this Beleg proves, once laid to one.</summary>
    public Guid? BuchungId { get; private set; }

    /// <summary>Set when a person discarded it: private, a duplicate, or not of this business. It is kept, not booked.</summary>
    public DateTimeOffset? VerworfenAm { get; private set; }

    /// <summary>Grows with every change; a save based on an older version is refused.</summary>
    public int Version { get; private set; }

    public string DisplayLabel => FileName ?? DocumentId;

    public static Beleg Create(
        Guid id,
        Guid mandantId,
        string documentId,
        string? fileName,
        string mediaType,
        long size,
        string sha256,
        Herkunft herkunft,
        string? urheber,
        DateTimeOffset eingegangenAm)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty)
        {
            throw new ArgumentException("A Beleg needs its ID and its Mandant.", nameof(id));
        }

        var check = new Checker()
            .Required("documentId", documentId, DocumentIdMaxLength)
            .Optional("fileName", fileName, FileNameMaxLength)
            .Required("mediaType", mediaType, MediaTypeMaxLength)
            .Defined("herkunft", (Herkunft?)herkunft)
            .Optional("urheber", urheber, Buchung.UrheberMaxLength);
        if (size < 0)
        {
            check.Add("size", FieldErrorCode.OutOfRange);
        }

        if (sha256 is null || !Sha256Shape().IsMatch(sha256))
        {
            check.Add("sha256", FieldErrorCode.InvalidValue);
        }

        if (check.Errors.Count > 0)
        {
            throw new ArgumentException($"The Beleg is not valid ({string.Join(", ", check.Errors.Select(error => $"{error.Field}: {error.Code}"))}).");
        }

        return new Beleg
        {
            Id = id,
            MandantId = mandantId,
            DocumentId = documentId.Trim(),
            FileName = Checker.Clean(fileName),
            MediaType = mediaType.Trim(),
            Size = size,
            Sha256 = sha256!,
            Herkunft = herkunft,
            Urheber = Checker.Clean(urheber),
            EingegangenAm = eingegangenAm,
        };
    }

    /// <summary>Lays the Beleg to a Buchung of the same Mandant, also to a reported one. Refused while discarded or laid to another.</summary>
    public void LinkTo(Buchung buchung)
    {
        ArgumentNullException.ThrowIfNull(buchung);
        if (buchung.MandantId != MandantId)
        {
            throw new RuleViolationException(RuleViolation.OtherMandant, "A Beleg can only prove a Buchung of its own Mandant.");
        }

        if (VerworfenAm is not null)
        {
            throw new RuleViolationException(RuleViolation.BelegDiscarded, "The Beleg is discarded; take that back first.");
        }

        if (BuchungId is { } current && current != buchung.Id)
        {
            throw new RuleViolationException(RuleViolation.BelegLinked, "The Beleg belongs to another Buchung already.");
        }

        if (BuchungId is null)
        {
            BuchungId = buchung.Id;
            Version++;
        }
    }

    /// <summary>Takes the Beleg off its Buchung; it waits for the Belegprüfung again.</summary>
    public void Unlink()
    {
        if (BuchungId is not null)
        {
            BuchungId = null;
            Version++;
        }
    }

    /// <summary>Discards the Beleg in the Belegprüfung. Refused while it proves a Buchung.</summary>
    public void Discard(DateTimeOffset now)
    {
        if (BuchungId is not null)
        {
            throw new RuleViolationException(RuleViolation.BelegLinked, "The Beleg proves a Buchung; take it off first.");
        }

        if (VerworfenAm is null)
        {
            VerworfenAm = now;
            Version++;
        }
    }

    /// <summary>Takes a discard back; the Beleg waits for the Belegprüfung again.</summary>
    public void Restore()
    {
        if (VerworfenAm is null)
        {
            throw new RuleViolationException(RuleViolation.BelegNotDiscarded, "The Beleg is not discarded.");
        }

        VerworfenAm = null;
        Version++;
    }

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Sha256Shape();
}
