using System.Globalization;
using HumerBuchhaltung.Domain.Auswertung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>
/// What a Prüflauf covers: a whole year (before the Jahresabschluss) or one Voranmeldungszeitraum (before reporting it).
/// <see cref="Zeitraum"/> is the Kennung of the period („2026-Q3“), null for the year.
/// </summary>
public sealed record PruefUmfang(int Jahr, DateOnly Von, DateOnly Bis, string? Zeitraum, string Bezeichnung)
{
    public bool GanzesJahr => Zeitraum is null;

    /// <summary>„2026“ or „2026-Q3“: how the last run of this scope is stored.</summary>
    public string Kennung => Zeitraum ?? Jahr.ToString(CultureInfo.InvariantCulture);

    public static PruefUmfang FuerJahr(int jahr) =>
        new(jahr, new DateOnly(jahr, 1, 1), new DateOnly(jahr, 12, 31), null, jahr.ToString(CultureInfo.InvariantCulture));

    public static PruefUmfang FuerZeitraum(Voranmeldungszeitraum zeitraum)
    {
        ArgumentNullException.ThrowIfNull(zeitraum);
        return new PruefUmfang(zeitraum.Jahr, zeitraum.Von, zeitraum.Bis, zeitraum.Kennung, zeitraum.Label);
    }

    public bool Enthaelt(DateOnly tag) => tag >= Von && tag <= Bis;
}

/// <summary>A period as a person names it, with its first and last day; for example the quarter of a workbook.</summary>
public sealed record PruefZeitraum(string Bezeichnung, DateOnly Von, DateOnly Bis)
{
    public bool Enthaelt(DateOnly tag) => tag >= Von && tag <= Bis;
}

/// <summary>One Position of a Buchung as the rules read it: the amounts as on the Beleg.</summary>
public sealed record PruefPosition(int Nr, string? Bezeichnung, Guid KategorieId, string Steuerschluessel, decimal Netto, decimal Umsatzsteuer, decimal Brutto, decimal? PrivatanteilProzent = null);

/// <summary>
/// A Buchung as the rules read it, Vorschläge of the Eingang included (<see cref="Status"/>). The service prepares it from
/// the books: <see cref="Stichtag"/> and <see cref="Zeitraum"/> as the Buchungsliste shows them (<c>BuchungPerioden</c>),
/// <see cref="GemeldetIn"/> the report of the period that holds it, <see cref="ErwarteterZeitraum"/> the period it stood in
/// where it came from (the quarter of a workbook of the takeover).
/// </summary>
public sealed record PruefBuchung
{
    public required Guid Id { get; init; }

    public required BuchungArt Art { get; init; }

    public BuchungStatus Status { get; init; } = BuchungStatus.Geprueft;

    public Herkunft Herkunft { get; init; } = Herkunft.Manuell;

    public required Guid GeschaeftspartnerId { get; init; }

    public required string Belegnummer { get; init; }

    public required DateOnly Belegdatum { get; init; }

    public DateOnly? Leistungsdatum { get; init; }

    public DateOnly? Zahlungsdatum { get; init; }

    public Guid? TechnischeAnlageId { get; init; }

    public int? EaJahr { get; init; }

    /// <summary>The day that decides its period, or the Belegdatum while it belongs to none yet (<see cref="StichtagVorlaeufig"/>).</summary>
    public required DateOnly Stichtag { get; init; }

    public bool StichtagVorlaeufig { get; init; }

    /// <summary>The Voranmeldungszeitraum it counts in („2026-Q3“); null while it counts in none.</summary>
    public string? Zeitraum { get; init; }

    /// <summary>The report of the period that holds it by its dates; with <see cref="Status"/> Geprueft it is a Nachtrag.</summary>
    public string? GemeldetIn { get; init; }

    /// <summary>The open period its Vorsteuer is caught up in, because its own (<see cref="NachgeholtAus"/>) was reported.</summary>
    public string? NachgeholtIn { get; init; }

    public string? NachgeholtAus { get; init; }

    /// <summary>The Buchung cancels another one.</summary>
    public bool IstStorno { get; init; }

    /// <summary>A Storno cancels this Buchung.</summary>
    public bool IstStorniert { get; init; }

    public int Belege { get; init; }

    /// <summary>The reason a person wrote with it; read by the review of the language model only, not part of <see cref="Stand"/>.</summary>
    public string? Begruendung { get; init; }

    /// <summary>When a person confirmed it; null for a Vorschlag.</summary>
    public DateTimeOffset? BestaetigtAm { get; init; }

    public required IReadOnlyList<PruefPosition> Positionen { get; init; }

    /// <summary>The period it stood in where it came from, for example the quarter of a workbook of the takeover; null when unknown.</summary>
    public PruefZeitraum? ErwarteterZeitraum { get; init; }

    public bool IstVorschlag => Status == BuchungStatus.Vorschlag;

    /// <summary>Neither a Storno nor cancelled by one: it stands for a document of its own.</summary>
    public bool Zaehlt => !IstStorno && !IstStorniert;

    public decimal Brutto => Positionen.Sum(position => position.Brutto);

    /// <summary>
    /// The day the Buchung came into these books (a Vorschlag handed in, or a Buchung entered); null when unknown. A date far
    /// from it is likely a typo.
    /// </summary>
    public DateTimeOffset? ErfasstAm { get; init; }

    /// <summary>
    /// What every hint about the Buchung depends on: Art, partner, number, Belegdatum and every Position (Kategorie, key,
    /// amounts, private share). Left out are the status (reporting or festschreiben changes nothing a decision was about) and
    /// the days of service and payment and the assigned year: entering a payment, as a bank statement does for many at once,
    /// must not undo „Beleg liegt auf Papier vor“. The rules that read those add <see cref="Termine"/> to their stand.
    /// </summary>
    public string Stand => string.Join(
        '|',
        new object?[] { Art, GeschaeftspartnerId, Belegnummer, Belegdatum }
            .Select(Text)
            .Concat(Positionen.OrderBy(position => position.Nr).Select(position => string.Join(
                ';',
                new object?[] { position.Nr, position.KategorieId, position.Steuerschluessel, position.Netto, position.Umsatzsteuer, position.Brutto, position.PrivatanteilProzent }.Select(Text)))));

    /// <summary>Leistungsdatum, Zahlungsdatum and assigned year: the part of the stand of the rules of days and periods.</summary>
    public string Termine => string.Join('|', new object?[] { Leistungsdatum, Zahlungsdatum, EaJahr }.Select(Text));

    private static string Text(object? value) => value switch
    {
        null => string.Empty,
        DateOnly day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        decimal amount => amount.ToString("0.00##", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };
}

/// <summary>A Geschäftspartner as the rules read it.</summary>
public sealed record PruefPartner(Guid Id, string Name, string? Uid = null, string Land = "AT", IReadOnlyList<string>? Ibans = null, string? DefaultSteuerschluessel = null)
{
    public IReadOnlyList<string> IbanListe => Ibans ?? [];

    public string Stand => string.Join('|', Name, Uid, Land, string.Join(',', IbanListe), DefaultSteuerschluessel);
}

/// <summary>A Kategorie with the line of the Einnahmen-Ausgaben-Rechnung it names for the year of the run (null: none).</summary>
public sealed record PruefKategorie(Guid Id, string Name, KategorieKind Kind, string? Zeile = null, bool NichtAnsetzbar = false)
{
    public string Stand => string.Join('|', Name, Kind, Zeile, NichtAnsetzbar);
}

/// <summary>A stored Beleg: how it is called, when it arrived, the Buchung it proves (null: it waits for the Belegprüfung).</summary>
public sealed record PruefBeleg(Guid Id, string Bezeichnung, DateTimeOffset EingegangenAm, Guid? BuchungId = null, bool Verworfen = false)
{
    public bool WartetAufPruefung => BuchungId is null && !Verworfen;
}

/// <summary>
/// What the Belegerkennung read off a Beleg: the partner it found among the Geschäftspartner (<see cref="ErkannterPartnerId"/>),
/// otherwise the name it read (<see cref="GelesenerPartner"/>), and the number of the document.
/// </summary>
public sealed record PruefErkennung(Guid BelegId, Guid? ErkannterPartnerId, string? GelesenerPartner, string? Belegnummer);

/// <summary>A period for which a Vorlage expects a Buchung and none is there (<c>VorlagenAbgleich.Fehlende</c>).</summary>
public sealed record PruefFehlendeVorlage(Guid VorlageId, string Bezeichnung, string Zeitraum, DateOnly Von, DateOnly Bis, decimal ErwartetBrutto);

/// <summary>A Kennzahl of a reported period whose figure from today's data differs from the one reported.</summary>
public sealed record PruefKennzahlAbweichung(string Kennzahl, string Label, decimal Gemeldet, decimal Heute);

/// <summary>A reported Voranmeldungszeitraum whose figures from today's data differ from the report (<c>UvaVergleich</c>).</summary>
public sealed record PruefUvaAbweichung(string Kennung, string Bezeichnung, IReadOnlyList<PruefKennzahlAbweichung> Kennzahlen);

/// <summary>A hint of the Einnahmen-Ausgaben-Rechnung about one of its items (<see cref="PostenHinweis"/>), with what the item is.</summary>
public sealed record PruefAuswertungsposten(Guid? BuchungId, int? Nr, Guid? WirtschaftsgutId, PostenHinweis Hinweis, decimal Netto, string Text, string? Zeile);

/// <summary>
/// A Position of the year that counts in no line of the Einnahmen-Ausgaben-Rechnung by mistake (its „nicht zugeordnet“), with
/// its Kategorie (<see cref="KategorieId"/> null when it could not be told) and why.
/// </summary>
public sealed record PruefNichtZugeordnet(Guid? BuchungId, int? Nr, Guid? KategorieId, string Kategorie, NichtZugeordnetGrund Grund);

/// <summary>A Buchung that may be assigned to the neighbouring year in the Einnahmen-Ausgaben-Rechnung (§ 19 EStG), or was.</summary>
public sealed record PruefJahreswechsel(Guid BuchungId, DateOnly Zahlungsdatum, DateOnly Leistungsdatum, int Zieljahr, bool Zugeordnet);

/// <summary>The result of one technische Anlage in the Einnahmen-Ausgaben-Rechnung of the year.</summary>
public sealed record PruefAnlagenergebnis(Guid TechnischeAnlageId, string Name, decimal Einnahmen, decimal Abschreibung);

public enum PruefGrenzeArt
{
    /// <summary>The turnover limit of the Kleinunternehmerregelung (§ 6 Abs. 1 Z 27 UStG).</summary>
    Kleinunternehmer,

    /// <summary>The limit of the income for the exemption from the GSVG pension and health insurance (§ 4 Abs. 1 Z 7 GSVG).</summary>
    GsvgEinkuenfte,

    /// <summary>The limit of the turnover for the same exemption.</summary>
    GsvgUmsatz,
}

/// <summary>
/// A limit of the year that is near or exceeded, as its own counter found (the counting belongs to the counter): the figure, the
/// limit, and for the Kleinunternehmer the tolerance above which the exemption ends at once (<see cref="Toleranzgrenze"/>).
/// </summary>
public sealed record PruefGrenze(PruefGrenzeArt Art, bool Ueberschritten, decimal Betrag, decimal Grenze, decimal? Toleranzgrenze = null);

/// <summary>
/// The electricity of a Standort in the year: the value per kWh the Eigenverbrauch is valued with (euro, net; null while
/// none), the kWh fed in and sold (null while unknown) and the technische Anlagen at the Standort, whose feed-in credit notes
/// pay for that electricity.
/// </summary>
public sealed record PruefStrom(Guid StandortId, string StandortName, decimal? WertJeKwh, decimal? VerkaufKwh, IReadOnlyList<Guid> Anlagen);

/// <summary>
/// Everything a Prüflauf reads, prepared by the service in one round of queries: the Buchungen of the scope
/// (<see cref="Buchungen"/>), those to compare them with (<see cref="Vergleich"/>: the scope and the year before, so that
/// a duplicate across the turn of the year and the usual amounts of a partner are found), the master data, the Belege and
/// what the services that own them say (missing Buchungen of the Vorlagen, the UVA, the Einnahmen-Ausgaben-Rechnung, the
/// counters of the limits, the Eigenverbrauch). Facts of the year are only filled for a run of the whole year.
/// </summary>
public sealed record PruefGrundlagen
{
    public required PruefUmfang Umfang { get; init; }

    /// <summary>Today in Austria; nothing in the rules reads the clock.</summary>
    public required DateOnly Heute { get; init; }

    /// <summary>The rule set of the year of the scope; null for a year without one.</summary>
    public Jahresregelwerk? Regelwerk { get; init; }

    public IReadOnlyList<PruefBuchung> Buchungen { get; init; } = [];

    public IReadOnlyList<PruefBuchung> Vergleich { get; init; } = [];

    /// <summary>
    /// For a year: Buchungen that came into the books in it (entered, handed in, or a row of its takeover) but count in another
    /// year by their dates. Only the rule of the year typo reads them: „2023“ typed for „2026“ moves a Buchung out of the year.
    /// </summary>
    public IReadOnlyList<PruefBuchung> ImJahrErfasst { get; init; } = [];

    public IReadOnlyList<PruefPartner> Partner { get; init; } = [];

    public IReadOnlyList<PruefKategorie> Kategorien { get; init; } = [];

    public IReadOnlyList<Steuerprofil> Steuerprofile { get; init; } = [];

    public IReadOnlyList<PruefBeleg> Belege { get; init; } = [];

    public IReadOnlyList<PruefErkennung> Erkennungen { get; init; } = [];

    public IReadOnlyList<PruefFehlendeVorlage> FehlendeVorlagen { get; init; } = [];

    public IReadOnlyList<PruefUvaAbweichung> UvaAbweichungen { get; init; } = [];

    public IReadOnlyList<PruefAuswertungsposten> Auswertungsposten { get; init; } = [];

    public IReadOnlyList<PruefNichtZugeordnet> NichtZugeordnet { get; init; } = [];

    public IReadOnlyList<PruefJahreswechsel> Jahreswechsel { get; init; } = [];

    public IReadOnlyList<PruefAnlagenergebnis> Anlagenergebnisse { get; init; } = [];

    public IReadOnlyList<PruefGrenze> Grenzen { get; init; } = [];

    public IReadOnlyList<PruefStrom> Strom { get; init; } = [];

    /// <summary>The Buchungen of the scope and those to compare with, each once.</summary>
    internal IEnumerable<PruefBuchung> AlleBuchungen => Buchungen.Concat(Vergleich).DistinctBy(buchung => buchung.Id);

    internal PruefPartner? PartnerVon(Guid id) => Partner.FirstOrDefault(partner => partner.Id == id);

    internal PruefKategorie? KategorieVon(Guid id) => Kategorien.FirstOrDefault(kategorie => kategorie.Id == id);

    internal string PartnerName(Guid id) => PartnerVon(id)?.Name ?? "unbekannter Partner";

    /// <summary>„RE-2026-0142 vom 18.06.2026, Elektro Probe“; a Vorschlag of the Eingang says so.</summary>
    internal string Bezeichnung(PruefBuchung buchung) =>
        $"{buchung.Belegnummer} vom {PruefText.Datum(buchung.Belegdatum)}, {PartnerName(buchung.GeschaeftspartnerId)}{(buchung.IstVorschlag ? " (Vorschlag im Eingang)" : string.Empty)}";

    internal PruefVerweis Verweis(PruefBuchung buchung) =>
        PruefVerweis.Of(PruefVerweisArt.Buchung, buchung.Id, Bezeichnung(buchung), buchung.Stand, buchung.Stichtag.Year);

    internal PruefVerweis Verweis(PruefPartner partner) =>
        PruefVerweis.Of(PruefVerweisArt.Geschaeftspartner, partner.Id, partner.Name, partner.Stand);

    internal PruefVerweis Verweis(PruefKategorie kategorie) =>
        PruefVerweis.Of(PruefVerweisArt.Kategorie, kategorie.Id, kategorie.Name, kategorie.Stand, Umfang.Jahr);

    internal PruefVerweis Verweis(PruefBeleg beleg) => PruefVerweis.Of(PruefVerweisArt.Beleg, beleg.Id, beleg.Bezeichnung);
}
