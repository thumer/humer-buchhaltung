using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;
using static HumerBuchhaltung.Infrastructure.Postfach.DemoPostfachDokumente;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// Demo mode only: an invented mailbox at „Microsoft“, held in memory, without any network. One account, four folders, and
/// mails received in the last days before the start of the application, so the demo never looks old. It answers like the
/// real connectors: the mails of a folder from a moment on, the oldest first, at most as many as asked for; an attachment
/// longer than allowed is refused; an access other than the one <see cref="DemoPostfachAnmeldung"/> hands out is no longer
/// valid.
/// </summary>
/// <remarks>
/// One invoice of the PV firm arrives only once the demo data is seeded (<see cref="WeitereFreigeben"/>), so that „Jetzt
/// abholen“ finds something new. What each mail is for is described at <see cref="Nachrichten"/>.
/// </remarks>
internal sealed class DemoPostfach : IPostfach
{
    /// <summary>The access the demo sign-in hands out; invented, it opens nothing but this mailbox in memory.</summary>
    public const string Zugriffswert = "demo-zugriff-ohne-bedeutung";

    public const string KontoKennung = "demo-konto-belege";

    public const string KontoAdresse = "belege@beispiel.example";

    public const string Posteingang = "demo-ordner-posteingang";

    public const string OrdnerSonnenstrom = "demo-ordner-sonnenstrom";

    public const string OrdnerVermittlung = "demo-ordner-vermittlung";

    public const string Archiv = "demo-ordner-archiv";

    /// <summary>The invoice that arrives after the seeding.</summary>
    public const string SpaeterKennung = "demo-nachricht-sonnenstrom-6";

    private static readonly PostfachOrdnerEintrag[] Ordner =
    [
        new(Posteingang, "Posteingang"),
        new(OrdnerSonnenstrom, "Posteingang/Sonnenstrom"),
        new(OrdnerVermittlung, "Posteingang/Vermittlung"),
        new(Archiv, "Archiv"),
    ];

    private readonly IReadOnlyList<DemoPostfachNachricht> _nachrichten;
    private volatile bool _weitereFreigegeben;

    public DemoPostfach(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        _nachrichten = Nachrichten(time.GetUtcNow());
    }

    public PostfachAnbieter Anbieter => PostfachAnbieter.Microsoft;

    /// <summary>Whether the mail that arrives after the seeding is there.</summary>
    public bool WeitereFreigegeben => _weitereFreigegeben;

    /// <summary>Lets the mail arrive that waits for the end of the seeding.</summary>
    public void WeitereFreigeben() => _weitereFreigegeben = true;

    public Task<PostfachAntwort<PostfachKonto>> KontoAsync(PostfachZugriff zugriff, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Gueltig(zugriff)
            ? new PostfachAntwort<PostfachKonto>(new PostfachKonto(KontoKennung, KontoAdresse))
            : PostfachAntwort<PostfachKonto>.Failed(PostfachProblem.AnmeldungUngueltig, "InvalidAuthenticationToken"));
    }

    public Task<PostfachAntwort<IReadOnlyList<PostfachOrdnerEintrag>>> OrdnerAsync(PostfachZugriff zugriff, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Gueltig(zugriff)
            ? new PostfachAntwort<IReadOnlyList<PostfachOrdnerEintrag>>(Ordner)
            : PostfachAntwort<IReadOnlyList<PostfachOrdnerEintrag>>.Failed(PostfachProblem.AnmeldungUngueltig, "InvalidAuthenticationToken"));
    }

    public Task<PostfachAntwort<IReadOnlyList<string>>> NachrichtenAsync(PostfachZugriff zugriff, string ordnerKennung, DateTimeOffset ab, int hoechstens, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ordnerKennung);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Gueltig(zugriff))
        {
            return Task.FromResult(PostfachAntwort<IReadOnlyList<string>>.Failed(PostfachProblem.AnmeldungUngueltig, "InvalidAuthenticationToken"));
        }

        if (!Ordner.Any(ordner => ordner.Kennung == ordnerKennung))
        {
            return Task.FromResult(PostfachAntwort<IReadOnlyList<string>>.Failed(PostfachProblem.NichtGefunden, "ErrorItemNotFound"));
        }

        // As Microsoft Graph lists them: received at or after the moment, the oldest first.
        IReadOnlyList<string> kennungen =
        [
            .. Sichtbar()
                .Where(nachricht => nachricht.OrdnerKennung == ordnerKennung && nachricht.EmpfangenAm >= ab)
                .OrderBy(nachricht => nachricht.EmpfangenAm).ThenBy(nachricht => nachricht.Kennung, StringComparer.Ordinal)
                .Take(Math.Max(hoechstens, 0))
                .Select(nachricht => nachricht.Kennung),
        ];
        return Task.FromResult(new PostfachAntwort<IReadOnlyList<string>>(kennungen));
    }

    public Task<PostfachAntwort<PostfachNachrichtInhalt>> NachrichtAsync(PostfachZugriff zugriff, string nachrichtKennung, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nachrichtKennung);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Gueltig(zugriff))
        {
            return Task.FromResult(PostfachAntwort<PostfachNachrichtInhalt>.Failed(PostfachProblem.AnmeldungUngueltig, "InvalidAuthenticationToken"));
        }

        return Task.FromResult(Finden(nachrichtKennung) is { } nachricht
            ? new PostfachAntwort<PostfachNachrichtInhalt>(new PostfachNachrichtInhalt(
                nachricht.Kennung,
                nachricht.EmpfangenAm,
                nachricht.Absender,
                nachricht.Betreff,
                [.. nachricht.Anhaenge.Select(anhang => new PostfachAnhangEintrag(anhang.Kennung, anhang.Dateiname, anhang.Medientyp, anhang.Inhalt.LongLength, anhang.Eingebettet, IstDatei: true))]))
            : PostfachAntwort<PostfachNachrichtInhalt>.Failed(PostfachProblem.NichtGefunden, "ErrorItemNotFound"));
    }

    public Task<PostfachAntwort<Stream>> AnhangOeffnenAsync(PostfachZugriff zugriff, string nachrichtKennung, string anhangKennung, long hoechstensBytes, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nachrichtKennung);
        ArgumentException.ThrowIfNullOrWhiteSpace(anhangKennung);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Gueltig(zugriff))
        {
            return Task.FromResult(PostfachAntwort<Stream>.Failed(PostfachProblem.AnmeldungUngueltig, "InvalidAuthenticationToken"));
        }

        var anhang = Finden(nachrichtKennung)?.Anhaenge.FirstOrDefault(candidate => candidate.Kennung == anhangKennung);
        if (anhang is null)
        {
            return Task.FromResult(PostfachAntwort<Stream>.Failed(PostfachProblem.NichtGefunden, "ErrorItemNotFound"));
        }

        return Task.FromResult(anhang.Inhalt.LongLength > hoechstensBytes
            ? PostfachAntwort<Stream>.Failed(PostfachProblem.Abgelehnt, "too_large")
            : new PostfachAntwort<Stream>(new MemoryStream(anhang.Inhalt, writable: false)));
    }

    private static bool Gueltig(PostfachZugriff zugriff) =>
        zugriff is not null && string.Equals(zugriff.Token, Zugriffswert, StringComparison.Ordinal);

    private IEnumerable<DemoPostfachNachricht> Sichtbar() =>
        _nachrichten.Where(nachricht => !nachricht.Spaeter || _weitereFreigegeben);

    private DemoPostfachNachricht? Finden(string kennung) =>
        Sichtbar().FirstOrDefault(nachricht => string.Equals(nachricht.Kennung, kennung, StringComparison.Ordinal));

    /// <summary>
    /// The mails, received before <paramref name="jetzt"/>. Senders and subjects are invented, on <c>.example</c> domains.
    /// </summary>
    /// <remarks>
    /// <para>
    /// „Posteingang/Sonnenstrom“ (the folder of the PV firm): an invoice; an invoice with the terms and conditions (held back
    /// by the judgement); a mail without attachment; an offer as a Word file (not taken over: not a kind of file kept as a
    /// Beleg); an invoice addressed to the sole proprietorship; and the invoice that arrives after the seeding.
    /// </para>
    /// <para>„Posteingang/Vermittlung“ (the folder of the sole proprietorship): an invoice and a ticket.</para>
    /// <para>
    /// „Posteingang“ (shared by both firms): an invoice naming the PV firm and one naming the sole proprietorship (placed
    /// there), the photo of a receipt and an invoice to „Kunde“ (waiting under „Zuordnen“), a doctor's letter, a newsletter
    /// and a greeting with only a picture in its text (nothing kept).
    /// </para>
    /// </remarks>
    private static List<DemoPostfachNachricht> Nachrichten(DateTimeOffset jetzt)
    {
        DateTimeOffset Vor(int tage, int stunden) => jetzt.AddDays(-tage).AddHours(-stunden);
        static DemoPostfachDatei Pdf(string kennung, string dateiname) => new(kennung, dateiname, "application/pdf", Datei(dateiname));

        return
        [
            // Folder of the PV firm.
            new("demo-nachricht-sonnenstrom-1", OrdnerSonnenstrom, Vor(6, 3), "rechnung@modulreinigung-beispiel.example", "Rechnung MR-26-031",
                [Pdf("demo-anhang-s1-1", Modulreinigung)]),
            new("demo-nachricht-sonnenstrom-2", OrdnerSonnenstrom, Vor(5, 6), "office@monitoring-beispiel.example", "Ihre Rechnung und unsere AGB",
                [Pdf("demo-anhang-s2-1", Monitoring), Pdf("demo-anhang-s2-2", MonitoringAgb)]),
            new("demo-nachricht-sonnenstrom-3", OrdnerSonnenstrom, Vor(4, 2), "service@netzbetreiber-beispiel.example", "Bestätigung Ihrer Zählerstandsmeldung", []),
            new("demo-nachricht-sonnenstrom-4", OrdnerSonnenstrom, Vor(3, 5), "verkauf@solartechnik-beispiel.example", "Angebot Speichererweiterung",
                [new("demo-anhang-s4-1", Angebot, WordMedientyp, Datei(Angebot))]),
            new("demo-nachricht-sonnenstrom-5", OrdnerSonnenstrom, Vor(2, 4), "auftrag@druckerei-beispiel.example", "Rechnung Visitenkarten",
                [Pdf("demo-anhang-s5-1", Druckerei)]),
            new(SpaeterKennung, OrdnerSonnenstrom, Vor(0, 2), "rechnung@mobilfunk-beispiel.example", "Ihre Mobilfunkrechnung Dezember",
                [Pdf("demo-anhang-s6-1", Mobilfunk)], Spaeter: true),

            // Folder of the sole proprietorship.
            new("demo-nachricht-vermittlung-1", OrdnerVermittlung, Vor(5, 1), "werkstatt@autoservice-beispiel.example", "Rechnung Service Firmenwagen",
                [Pdf("demo-anhang-v1-1", Autoservice)]),
            new("demo-nachricht-vermittlung-2", OrdnerVermittlung, Vor(2, 7), "tickets@bahnreisen-beispiel.example", "Ihre Fahrkarte",
                [Pdf("demo-anhang-v2-1", Bahnreisen)]),

            // The shared Posteingang.
            new("demo-nachricht-posteingang-1", Posteingang, Vor(6, 1), "rechnung@baumarkt-beispiel.example", "Ihre Rechnung BB-2026-7781",
                [Pdf("demo-anhang-p1-1", Baumarkt)]),
            new("demo-nachricht-posteingang-2", Posteingang, Vor(5, 2), "versand@buerobedarf-beispiel.example", "Rechnung zu Ihrer Bestellung",
                [Pdf("demo-anhang-p2-1", Buerobedarf)]),
            new("demo-nachricht-posteingang-3", Posteingang, Vor(4, 5), "foto@familie-beispiel.example", "Kassenbon vom Samstag",
                [new("demo-anhang-p3-1", Kassenbon, "image/jpeg", Datei(Kassenbon))]),
            new("demo-nachricht-posteingang-4", Posteingang, Vor(3, 3), "kassa@elektrohandel-beispiel.example", "Ihr Einkauf bei Elektrohandel Muster",
                [Pdf("demo-anhang-p4-1", Elektrohandel)]),
            new("demo-nachricht-posteingang-5", Posteingang, Vor(3, 1), "ordination@praxis-beispiel.example", "Ihr Befund",
                [Pdf("demo-anhang-p5-1", Arztbrief)]),
            new("demo-nachricht-posteingang-6", Posteingang, Vor(2, 2), "news@gartenmarkt-beispiel.example", "Unsere Angebote im Dezember", []),
            new("demo-nachricht-posteingang-7", Posteingang, Vor(1, 4), "gruesse@nachbarschaft-beispiel.example", "Frohe Weihnachten",
                [new("demo-anhang-p7-1", Gruss, "image/png", Datei(Gruss), Eingebettet: true)]),
        ];
    }
}

/// <summary>One invented mail of <see cref="DemoPostfach"/>; <see cref="Spaeter"/>: it arrives after the seeding.</summary>
internal sealed record DemoPostfachNachricht(
    string Kennung,
    string OrdnerKennung,
    DateTimeOffset EmpfangenAm,
    string Absender,
    string Betreff,
    IReadOnlyList<DemoPostfachDatei> Anhaenge,
    bool Spaeter = false);

/// <summary>One attachment of an invented mail; <see cref="Eingebettet"/>: a picture shown inside the text.</summary>
internal sealed record DemoPostfachDatei(string Kennung, string Dateiname, string Medientyp, byte[] Inhalt, bool Eingebettet = false);
