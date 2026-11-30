namespace HumerBuchhaltung.Application.Export;

/// <summary>
/// How far a Jahresmappe may go. A year of a small business has dozens to a few hundred Belege of
/// a few megabytes each; <see cref="Standard"/> lies far above that and keeps one download from
/// running for hours. Beyond the limits the Mappe is refused before anything is written, with what
/// to do instead. Registered once; tests set smaller limits to reach the refusal.
/// </summary>
/// <param name="MaxBelege">At most this many Belege in one Mappe.</param>
/// <param name="MaxBytes">At most this many bytes of stored Belege in one Mappe.</param>
/// <param name="Zeitlimit">Writing a Mappe stops after this long, even while the browser still receives it.</param>
public sealed record JahresmappeGrenzen(int MaxBelege, long MaxBytes, TimeSpan Zeitlimit)
{
    /// <summary>5.000 Belege, 2 GiB, 30 minutes.</summary>
    public static JahresmappeGrenzen Standard { get; } = new(5_000, 2L * 1024 * 1024 * 1024, TimeSpan.FromMinutes(30));
}

/// <summary>
/// What a Jahresmappe of a year would contain, before it is fetched: how many Buchungen and Belege,
/// how many Buchungen lack a Beleg, how many Belege wait without a confirmed Buchung (in the
/// Belegprüfung, or at a Vorschlag in the Eingang), how many are discarded (they stay out), and the
/// size of the stored Belege. <see cref="Laeuft"/> says that a Mappe for the signed-in person is
/// being written right now; a second one is refused until it is done.
/// </summary>
/// <param name="BelegeOhneBuchung">All Belege of the folder „Ohne Buchung“, those at a Vorschlag included.</param>
/// <param name="BelegeAnVorschlaegen">Of those, the ones laid to a Vorschlag that waits in the Eingang.</param>
public sealed record JahresmappeUmfang(
    int Jahr,
    int Buchungen,
    int BuchungenOhneBeleg,
    int Belege,
    int BelegeOhneBuchung,
    int BelegeAnVorschlaegen,
    int VerworfeneBelege,
    long Bytes,
    bool ZuGross,
    int MaxBelege,
    long MaxBytes,
    bool Laeuft);

/// <summary>
/// A Jahresmappe ready to be written: everything it is made from is read and checked, so that
/// writing can no longer be refused. <see cref="WriteAsync"/> writes the ZIP archive to the stream
/// as it goes, a stored Beleg at a time, never the whole archive in memory. Disposing it ends the
/// one Mappe a person may have running; the caller disposes it once the response is over.
/// </summary>
public interface IJahresmappe : IAsyncDisposable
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
/// confirmed Buchung yet – waiting in the Belegprüfung or at a Vorschlag in the Eingang – belong to the
/// year they arrived in and go into a folder „Ohne Buchung“; the index says where each waits.
/// Discarded Belege stay out and are only counted.
/// </remarks>
public interface IJahresmappeService
{
    /// <summary>What the Mappe of <paramref name="jahr"/> would contain; null when there is no rule set for the year.</summary>
    Task<JahresmappeUmfang?> UmfangAsync(int jahr, CancellationToken cancellationToken);

    /// <summary>
    /// Reads and checks everything; refused without rule set, beyond <see cref="JahresmappeGrenzen"/>,
    /// and while another Mappe of the signed-in person is still being written.
    /// </summary>
    Task<JahresmappeResult> PrepareAsync(ExportAnfrage anfrage, CancellationToken cancellationToken);
}
