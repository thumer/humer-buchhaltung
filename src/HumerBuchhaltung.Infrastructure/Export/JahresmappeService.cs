using System.IO.Compression;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Backup;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Export;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Infrastructure.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Infrastructure.Export;

/// <remarks>
/// <para>
/// Layout of the archive (entry names in plain ASCII, so that every unpacker shows them alike):
/// <c>&lt;Mandant&gt;/&lt;Jahr&gt;/Auswertungen/…</c> with the workbook and the PDFs,
/// <c>&lt;Mandant&gt;/&lt;Jahr&gt;/Belegverzeichnis &lt;Jahr&gt;.xlsx</c>, and
/// <c>&lt;Mandant&gt;/&lt;Jahr&gt;/Belege/&lt;n&gt;. Quartal/&lt;Belegdatum&gt;_&lt;Partner&gt;_&lt;Belegnummer&gt;.&lt;Endung&gt;</c>,
/// the quarter of the Buchung's Stichtag; Belege laid to no confirmed Buchung in <c>Belege/Ohne Buchung/</c>.
/// Names are made unique by a counter and come out the same as long as the books do not change.
/// </para>
/// <para>
/// Everything the archive is made from is read, checked and laid out while preparing; the evaluations
/// are files of a few hundred kilobytes and built in memory then. Writing streams: the archive goes to
/// the response as it is built, each stored Beleg copied from the document store into its entry in
/// small blocks, so that neither the archive nor a document is ever held in memory as a whole.
/// </para>
/// <para>
/// The parts are read one after the other, not in one snapshot: a Buchung saved during the second or
/// two of preparing can be in the evaluations and not yet in the index, or the other way round. A
/// snapshot would need snapshot isolation switched on for the database, or a serializable read that
/// keeps everyone from saving while the Mappe is prepared; for a family's books, with the moment of
/// the export printed on every file and a fresh Mappe a click away, neither is worth it.
/// </para>
/// </remarks>
internal sealed partial class JahresmappeService(
    AppDbContext context,
    JahresdatenLeser leser,
    IBuchungService buchungen,
    IDocumentStore documents,
    IActorProvider actors,
    JahresmappeSperre sperre,
    JahresmappeGrenzen grenzen,
    ILogger<JahresmappeService> logger) : IJahresmappeService
{
    private const string OhneBuchungOrdner = "Belege/Ohne Buchung";

    public const string WartetInDerBelegpruefung = "in der Belegprüfung";
    public const string WartetAmVorschlag = "an einem Vorschlag im Eingang";

    public async Task<JahresmappeUmfang?> UmfangAsync(int jahr, CancellationToken cancellationToken) =>
        Regelwerke.Exists(jahr) ? (await InhaltAsync(jahr, await BuchungenImJahrAsync(jahr, cancellationToken), cancellationToken)).Umfang : null;

    public async Task<JahresmappeResult> PrepareAsync(ExportAnfrage anfrage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        if (!Regelwerke.Exists(anfrage.Jahr))
        {
            return JahresmappeResult.Failed(ExportFailure.KeinRegelwerk);
        }

        var person = actors.Current.Id;
        var lease = person is { } id ? sperre.Betreten(id) : null;
        if (person is not null && lease is null)
        {
            LogAlreadyRunning(logger, anfrage.Jahr, person);
            return JahresmappeResult.Failed(ExportFailure.LaeuftSchon);
        }

        try
        {
            var result = await PrepareAsync(anfrage, person, lease, cancellationToken);
            if (result.Mappe is not null)
            {
                lease = null;
            }

            return result;
        }
        finally
        {
            lease?.Dispose();
        }
    }

    private async Task<JahresmappeResult> PrepareAsync(ExportAnfrage anfrage, Guid? person, IDisposable? lease, CancellationToken cancellationToken)
    {
        var liste = (await buchungen.ListAsync(anfrage.Jahr, cancellationToken))?.Buchungen ?? [];
        var inhalt = await InhaltAsync(anfrage.Jahr, [.. liste.Select(MappenBuchung.Of)], cancellationToken);
        if (inhalt.Umfang.ZuGross)
        {
            LogTooLarge(logger, anfrage.Jahr, inhalt.Umfang.Belege, inhalt.Umfang.Bytes, person);
            return JahresmappeResult.Failed(ExportFailure.ZuGross, inhalt.Umfang);
        }

        if (await leser.LoadAsync(anfrage, cancellationToken) is not { } daten)
        {
            return JahresmappeResult.Failed(ExportFailure.KeinRegelwerk);
        }

        var kopf = daten.Kopf;
        var wurzel = $"{ExportDateinamen.Ascii(kopf.Dateiname, 60)}/{kopf.Jahr}";
        var auswertungen = $"{wurzel}/Auswertungen";
        var dateien = new List<(string Pfad, byte[] Inhalt)>
        {
            ($"{wurzel}/{ExportDateinamen.Ascii($"Belegverzeichnis {kopf.Jahr}.xlsx")}", Belegverzeichnis.Erstellen(kopf, inhalt.Index, inhalt.OhneBuchung, inhalt.Umfang.VerworfeneBelege)),
            ($"{auswertungen}/{ExportDateinamen.Ascii($"Auswertungen {kopf.Jahr}.xlsx")}", ExcelMappe.Auswertungen(daten)),
            (
                $"{auswertungen}/{ExportDateinamen.Ascii($"Einnahmen-Ausgaben-Rechnung {kopf.Jahr}{(daten.MitBegruendungen ? " mit Begründungen" : string.Empty)}.pdf")}",
                PdfAuswertungen.EinnahmenAusgaben(kopf, daten.Rechnung, daten.MitBegruendungen, daten.Begruendung)
            ),
        };
        foreach (var periode in daten.Uva)
        {
            dateien.Add(($"{auswertungen}/{ExportDateinamen.Ascii($"UVA {periode.Zeitraum.Kennung} {periode.Zeitraum.Bezeichnung}.pdf")}", PdfAuswertungen.Uva(kopf, periode, daten.Positionen)));
        }

        dateien.Add(($"{auswertungen}/{ExportDateinamen.Ascii($"Anlagenverzeichnis {kopf.Jahr}.pdf")}", PdfAuswertungen.Anlagenverzeichnis(kopf, daten.Verzeichnis, daten.Anlagen)));

        var mappe = new Jahresmappe(
            ExportService.Dateiname(kopf, "Jahresmappe", ".zip"),
            inhalt.Umfang with { Laeuft = true },
            kopf.ExportiertAm,
            dateien,
            [.. inhalt.Belege.Select(beleg => beleg with { Pfad = $"{wurzel}/{beleg.Pfad}" })],
            documents,
            grenzen.Zeitlimit,
            person,
            lease,
            logger);
        return JahresmappeResult.Ok(mappe);
    }

    /// <summary>A stored Beleg as it goes into the archive.</summary>
    internal sealed record MappenBeleg(Guid Id, string Pfad, string DocumentId, long Size, DateTimeOffset EingegangenAm);

    /// <summary>
    /// A Buchung of the year as far as the Mappe needs it; with its view for the index when the Mappe is
    /// prepared, without one when only its size is asked for.
    /// </summary>
    private sealed record MappenBuchung(Guid Id, DateOnly Stichtag, DateOnly Belegdatum, string PartnerName, string Belegnummer, bool BelegErwartet, BuchungView? View)
    {
        public static MappenBuchung Of(BuchungView view) =>
            new(view.Id, view.Stichtag, view.Belegdatum, view.PartnerName, view.Belegnummer, view.StornoVonId is null, view);
    }

    /// <summary>The columns of a Beleg the Mappe needs, read without the rest of the row.</summary>
    private sealed record BelegZeile(
        Guid Id,
        Guid? BuchungId,
        bool AnVorschlag,
        string DocumentId,
        string? FileName,
        string MediaType,
        long Size,
        DateTimeOffset EingegangenAm,
        DateTimeOffset? VerworfenAm,
        Herkunft Herkunft);

    private sealed record Inhalt(JahresmappeUmfang Umfang, IReadOnlyList<IndexBuchung> Index, IReadOnlyList<IndexBeleg> OhneBuchung, IReadOnlyList<MappenBeleg> Belege);

    /// <summary>
    /// The confirmed Buchungen whose Stichtag falls into the year, by the same rule as
    /// <see cref="IBuchungService.ListAsync"/>, but without what only the screens need (names, Belege):
    /// enough to count for <see cref="UmfangAsync"/>.
    /// </summary>
    private async Task<IReadOnlyList<MappenBuchung>> BuchungenImJahrAsync(int jahr, CancellationToken cancellationToken)
    {
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        // With the Positionen: their keys decide the Stichtag of an innergemeinschaftlicher Erwerb.
        var kandidaten = await BuchungenQuery.Kandidaten(context.Set<Buchung>().AsNoTracking(), new DateOnly(jahr, 1, 1), new DateOnly(jahr, 12, 31))
            .Where(buchung => buchung.Status != BuchungStatus.Vorschlag)
            .ToListAsync(cancellationToken);
        return
        [
            .. kandidaten
                .Select(buchung => (Buchung: buchung, Stichtag: perioden.Stichtag(buchung).Tag))
                .Where(entry => entry.Stichtag.Year == jahr)
                .Select(entry => new MappenBuchung(entry.Buchung.Id, entry.Stichtag, entry.Buchung.Belegdatum, string.Empty, entry.Buchung.Belegnummer, entry.Buchung.StornoVonId is null, null)),
        ];
    }

    /// <summary>
    /// Only the Belege the Mappe of the year can hold, chosen in the database: those of its Buchungen, and
    /// those that arrived around the year and wait without a confirmed Buchung or were discarded (the
    /// exact year of arrival, on the clock in Austria, is decided after reading).
    /// </summary>
    private async Task<List<BelegZeile>> BelegeAsync(int jahr, IReadOnlyList<Guid> buchungIds, CancellationToken cancellationToken)
    {
        var ids = buchungIds.ToList();
        var von = new DateTimeOffset(jahr, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(-1);
        var bis = new DateTimeOffset(jahr + 1, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(1);
        var vorschlaege = context.Set<Buchung>().IgnoreAutoIncludes().Where(buchung => buchung.Status == BuchungStatus.Vorschlag).Select(buchung => buchung.Id);
        return await context.Set<Beleg>().AsNoTracking()
            .Where(beleg => (beleg.BuchungId != null && ids.Contains(beleg.BuchungId.Value))
                || (beleg.EingegangenAm >= von && beleg.EingegangenAm < bis && (beleg.BuchungId == null || vorschlaege.Contains(beleg.BuchungId.Value))))
            .Select(beleg => new BelegZeile(
                beleg.Id,
                beleg.BuchungId,
                beleg.BuchungId != null && vorschlaege.Contains(beleg.BuchungId.Value),
                beleg.DocumentId,
                beleg.FileName,
                beleg.MediaType,
                beleg.Size,
                beleg.EingegangenAm,
                beleg.VerworfenAm,
                beleg.Herkunft))
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Which Belege go into the Mappe of the year and under which name: those of the Buchungen of the
    /// year, by quarter; and those laid to no Buchung or only to a Vorschlag that arrived in the year.
    /// Paths relative to the year's folder.
    /// </summary>
    private async Task<Inhalt> InhaltAsync(int jahr, IReadOnlyList<MappenBuchung> imJahr, CancellationToken cancellationToken)
    {
        var belege = await BelegeAsync(jahr, [.. imJahr.Select(buchung => buchung.Id)], cancellationToken);
        var jeBuchung = belege.Where(beleg => beleg.BuchungId is not null && !beleg.AnVorschlag).ToLookup(beleg => beleg.BuchungId!.Value);
        var vergeben = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var index = new List<IndexBuchung>();
        var imArchiv = new List<MappenBeleg>();
        var ohneBelegZahl = 0;

        foreach (var buchung in imJahr
                     .OrderBy(buchung => buchung.Stichtag)
                     .ThenBy(buchung => buchung.Belegnummer, StringComparer.Ordinal)
                     .ThenBy(buchung => buchung.Id))
        {
            var quartal = ((buchung.Stichtag.Month - 1) / 3) + 1;
            var stamm = Stamm($"{buchung.Belegdatum:yyyy-MM-dd}", ExportDateinamen.Teil(buchung.PartnerName, 30), ExportDateinamen.Teil(buchung.Belegnummer, 30));
            var eigene = jeBuchung[buchung.Id].OrderBy(beleg => beleg.EingegangenAm).ThenBy(beleg => beleg.Id).ToList();
            var dateien = new List<string>();
            for (var nummer = 0; nummer < eigene.Count; nummer++)
            {
                var beleg = eigene[nummer];
                var pfad = Eindeutig(vergeben, $"Belege/{quartal}. Quartal", nummer == 0 ? stamm : $"{stamm}_{nummer + 1}", Endung(beleg));
                dateien.Add(pfad);
                imArchiv.Add(new MappenBeleg(beleg.Id, pfad, beleg.DocumentId, beleg.Size, beleg.EingegangenAm));
            }

            if (buchung.BelegErwartet && dateien.Count == 0)
            {
                ohneBelegZahl++;
            }

            if (buchung.View is { } view)
            {
                index.Add(new IndexBuchung(view, dateien, buchung.BelegErwartet));
            }
        }

        // A Beleg laid to a Vorschlag is not booked yet: the Buchungen of the year leave Vorschläge out, so it
        // goes with the Belege without a Buchung, and the index says it waits at a Vorschlag in the Eingang.
        var ohneBuchung = new List<IndexBeleg>();
        var anVorschlaegen = 0;
        var verworfen = 0;
        foreach (var beleg in belege
                     .Where(beleg => (beleg.BuchungId is null || beleg.AnVorschlag) && BuchungenQuery.InAustria(beleg.EingegangenAm).Year == jahr)
                     .OrderBy(beleg => beleg.EingegangenAm)
                     .ThenBy(beleg => beleg.Id))
        {
            if (beleg.VerworfenAm is not null)
            {
                verworfen++;
                continue;
            }

            var name = ExportDateinamen.Teil(OhneEndung(beleg.FileName), 40);
            var stamm = Stamm($"{BuchungenQuery.InAustria(beleg.EingegangenAm):yyyy-MM-dd}", name.Length > 0 ? name : "Beleg");
            var pfad = Eindeutig(vergeben, OhneBuchungOrdner, stamm, Endung(beleg));
            anVorschlaegen += beleg.AnVorschlag ? 1 : 0;
            ohneBuchung.Add(new IndexBeleg(pfad, beleg.EingegangenAm, beleg.FileName, beleg.Herkunft, beleg.AnVorschlag ? WartetAmVorschlag : WartetInDerBelegpruefung));
            imArchiv.Add(new MappenBeleg(beleg.Id, pfad, beleg.DocumentId, beleg.Size, beleg.EingegangenAm));
        }

        var bytes = imArchiv.Sum(beleg => beleg.Size);
        var umfang = new JahresmappeUmfang(
            jahr,
            imJahr.Count,
            ohneBelegZahl,
            imArchiv.Count,
            ohneBuchung.Count,
            anVorschlaegen,
            verworfen,
            bytes,
            imArchiv.Count > grenzen.MaxBelege || bytes > grenzen.MaxBytes,
            grenzen.MaxBelege,
            grenzen.MaxBytes,
            actors.Current.Id is { } person && sperre.Laeuft(person));
        return new Inhalt(umfang, index, ohneBuchung, imArchiv);
    }

    /// <summary>The parts of a name joined by „_“, empty parts left out.</summary>
    private static string Stamm(params string[] teile) => string.Join('_', teile.Where(teil => teil.Length > 0));

    /// <summary>„Belege/3. Quartal/2026-08-14_Elektro-Probe_EP-2026-117.pdf“; a second one with the same name gets „_2“.</summary>
    private static string Eindeutig(HashSet<string> vergeben, string ordner, string stamm, string endung)
    {
        var pfad = $"{ordner}/{stamm}{endung}";
        for (var zaehler = 2; !vergeben.Add(pfad); zaehler++)
        {
            pfad = $"{ordner}/{stamm}_{zaehler}{endung}";
        }

        return pfad;
    }

    /// <summary>The name as uploaded without its ending; any character may be in it, so no path rules apply.</summary>
    private static string? OhneEndung(string? fileName)
    {
        var dot = fileName?.LastIndexOf('.') ?? -1;
        return dot > 0 ? fileName![..dot] : fileName;
    }

    /// <summary>The ending of the stored file, by the type checked at upload.</summary>
    private static string Endung(BelegZeile beleg) => beleg.MediaType switch
    {
        "application/pdf" => ".pdf",
        "image/jpeg" => ".jpg",
        "image/png" => ".png",
        "image/webp" => ".webp",
        _ => Path.GetExtension(beleg.DocumentId),
    };

    /// <summary>A Mappe ready to be written; see the remarks on <see cref="JahresmappeService"/>.</summary>
    private sealed class Jahresmappe(
        string fileName,
        JahresmappeUmfang umfang,
        DateTimeOffset exportiertAm,
        IReadOnlyList<(string Pfad, byte[] Inhalt)> dateien,
        IReadOnlyList<MappenBeleg> belege,
        IDocumentStore documents,
        TimeSpan zeitlimit,
        Guid? person,
        IDisposable? lease,
        ILogger logger) : IJahresmappe
    {
        public string FileName => fileName;

        public JahresmappeUmfang Umfang => umfang;

        public async Task WriteAsync(Stream output, CancellationToken cancellationToken)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(zeitlimit);
            var token = limit.Token;
            var geschrieben = 0;
            try
            {
                await using (var archive = await ZipArchive.CreateAsync(output, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, token))
                {
                    foreach (var (pfad, inhalt) in dateien)
                    {
                        var entry = archive.CreateEntry(pfad, CompressionLevel.Optimal);
                        entry.LastWriteTime = exportiertAm;
                        await using var target = await entry.OpenAsync(token);
                        await target.WriteAsync(inhalt, token);
                    }

                    foreach (var beleg in belege)
                    {
                        // Stored Belege are PDF and pictures, compressed already: stored as they are, quickly.
                        var entry = archive.CreateEntry(beleg.Pfad, CompressionLevel.NoCompression);
                        entry.LastWriteTime = beleg.EingegangenAm;
                        await using var source = await documents.OpenReadAsync(beleg.DocumentId, token)
                            ?? throw new InvalidOperationException($"The stored file of Beleg {beleg.Id} is missing.");
                        await using var target = await entry.OpenAsync(token);
                        await source.CopyToAsync(target, token);
                        geschrieben++;
                    }
                }

                await output.FlushAsync(token);
                LogWritten(logger, umfang.Jahr, geschrieben, umfang.Bytes, person);
            }
            catch (OperationCanceledException) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                LogTimedOut(logger, umfang.Jahr, geschrieben, belege.Count, person);
                throw;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                LogCancelled(logger, umfang.Jahr, geschrieben, belege.Count, person);
                throw;
            }
        }

        public ValueTask DisposeAsync()
        {
            lease?.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    // Log lines carry the year, counts, sizes and the ID of the person; never a name of a file, a partner, a person or a Mandant.
    [LoggerMessage(Level = LogLevel.Information, Message = "Jahresmappe {Jahr} written for {ActorId}: {Belege} Belege, {Bytes} bytes of stored files.")]
    private static partial void LogWritten(ILogger logger, int jahr, int belege, long bytes, Guid? actorId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Jahresmappe {Jahr} for {ActorId} cancelled by the client after {Geschrieben} of {Belege} Belege.")]
    private static partial void LogCancelled(ILogger logger, int jahr, int geschrieben, int belege, Guid? actorId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jahresmappe {Jahr} for {ActorId} stopped at the time limit after {Geschrieben} of {Belege} Belege.")]
    private static partial void LogTimedOut(ILogger logger, int jahr, int geschrieben, int belege, Guid? actorId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Jahresmappe {Jahr} for {ActorId} refused: {Belege} Belege, {Bytes} bytes exceed the limits.")]
    private static partial void LogTooLarge(ILogger logger, int jahr, int belege, long bytes, Guid? actorId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Jahresmappe {Jahr} for {ActorId} refused: another one is still being written.")]
    private static partial void LogAlreadyRunning(ILogger logger, int jahr, Guid? actorId);
}
