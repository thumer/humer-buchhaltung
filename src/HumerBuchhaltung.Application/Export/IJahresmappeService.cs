namespace HumerBuchhaltung.Application.Export;

/// <summary>
/// How far a Jahresmappe may go. A year of a small business has dozens to a few hundred Belege of
/// a few megabytes each; the limits lie far above that and keep one download from running for hours.
/// Beyond them the Mappe is refused before anything is written, with what to do instead.
/// </summary>
public static class JahresmappeGrenzen
{
    /// <summary>At most this many Belege in one Mappe.</summary>
    public const int MaxBelege = 5_000;

    /// <summary>At most 2 GiB of stored Belege in one Mappe.</summary>
    public const long MaxBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>Writing a Mappe stops after this long, even while the browser still receives it.</summary>
    public static readonly TimeSpan Zeitlimit = TimeSpan.FromMinutes(30);
}

/// <summary>
/// What a Jahresmappe of a year would contain, before it is fetched: how many Buchungen and Belege,
/// how many Buchungen lack a Beleg, how many Belege wait without a Buchung, how many are discarded
/// (they stay out), and the size of the stored Belege.
/// </summary>
public sealed record JahresmappeUmfang(
    int Jahr,
    int Buchungen,
    int BuchungenOhneBeleg,
    int Belege,
    int BelegeOhneBuchung,
    int VerworfeneBelege,
    long Bytes,
    bool ZuGross,
    int MaxBelege,
    long MaxBytes);

/// <summary>
/// A Jahresmappe ready to be written: everything it is made from is read and checked, so that
/// writing can no longer be refused. <see cref="WriteAsync"/> writes the ZIP archive to the stream
/// as it goes, a stored Beleg at a time, never the whole archive in memory.
/// </summary>
public interface IJahresmappe
{
    string FileName { get; }

    JahresmappeUmfang Umfang { get; }

    Task WriteAsync(Stream output, CancellationToken cancellationToken);
}

public sealed record JahresmappeResult(IJahresmappe? Mappe, ExportFailure? Failure, JahresmappeUmfang? Umfang)
{
    public static JahresmappeResult Ok(IJahresmappe mappe) => new(mappe, null, mappe.Umfang);

    public static JahresmappeResult Failed(ExportFailure failure, JahresmappeUmfang? umfang = null) => new(null, failure, umfang);
}

/// <summary>
/// The Jahresmappe of the Mandant open in the current request (requirement: everything of a year in
/// one folder structure <c>Mandant\Jahr\…</c>): the evaluations as Excel and PDF, every Beleg of the
/// year by quarter, and an index of every Buchung with the files of its Belege.
/// </summary>
/// <remarks>
/// A Beleg belongs to the year of its Buchung by the Stichtag the evaluations use. Belege laid to no
/// Buchung yet belong to the year they arrived in and go into a folder „Ohne Buchung“; discarded
/// Belege stay out and are only counted.
/// </remarks>
public interface IJahresmappeService
{
    /// <summary>What the Mappe of <paramref name="jahr"/> would contain; null when there is no rule set for the year.</summary>
    Task<JahresmappeUmfang?> UmfangAsync(int jahr, CancellationToken cancellationToken);

    /// <summary>Reads and checks everything; refused without rule set or beyond <see cref="JahresmappeGrenzen"/>.</summary>
    Task<JahresmappeResult> PrepareAsync(ExportAnfrage anfrage, CancellationToken cancellationToken);
}
