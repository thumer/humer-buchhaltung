namespace HumerBuchhaltung.Domain.Bank;

/// <summary>Where the lines of a statement were read from.</summary>
public enum BankauszugArt
{
    /// <summary>The CSV export of „Mein ELBA“: the main way, with the bank's own time stamp per line.</summary>
    Csv,

    /// <summary>The PDF list of „Mein ELBA“ (Umsatzliste), read from its text: the substitute, less certain.</summary>
    Pdf,
}

/// <summary>
/// One line of a statement as read, before it is stored. <see cref="Betrag"/> is negative for money going out.
/// <see cref="BankZeitstempel"/> is the time stamp the CSV carries per line (dd.MM.yyyy HH:mm:ss:fff); the PDF has none.
/// <see cref="Text"/> is the free text with its blanks collapsed.
/// </summary>
public sealed record Bankzeile(
    DateOnly Buchungsdatum,
    DateOnly? Valuta,
    decimal Betrag,
    string Waehrung,
    string Text,
    string? BankZeitstempel,
    BankzeileTeile Teile);

/// <summary>
/// What the PDF states about its lines, to compare with what was read: the balance before and after, and the sums of credits
/// and debits. Null where the PDF does not print it.
/// </summary>
public sealed record BankauszugKontrolle(decimal? Anfangssaldo, decimal? Endsaldo, decimal? Gutschriften, decimal? Lastschriften);

/// <summary>Why a file is not taken as a statement. The interface says it in a sentence, with the line or page.</summary>
public enum LesefehlerGrund
{
    /// <summary>The file is empty or has no line.</summary>
    Leer,

    /// <summary>The file is no text (binary content, control characters).</summary>
    KeinText,

    /// <summary>A line does not have the six columns separated by semicolons.</summary>
    Spaltenzahl,

    /// <summary>A quotation mark opens a text that never closes.</summary>
    OffenesAnfuehrungszeichen,

    Buchungsdatum,
    Valuta,
    Betrag,

    /// <summary>A currency other than euro: only euro accounts are read.</summary>
    Waehrung,

    /// <summary>The time stamp of the bank is not in the form dd.MM.yyyy HH:mm:ss:fff.</summary>
    Zeitstempel,

    /// <summary>The text of a line is longer than the application keeps.</summary>
    TextZuLang,

    /// <summary>More lines than one statement has.</summary>
    ZuVieleZeilen,

    /// <summary>The PDF has no text layer (a scan): its lines cannot be read without guessing.</summary>
    KeineTextschicht,

    /// <summary>The PDF does not have the columns of the ELBA list (Datum, Buchungstext, Valuta, Betrag).</summary>
    PdfAufbau,

    /// <summary>A row of the PDF fits neither a new line nor the text of the one before.</summary>
    PdfZeile,

    /// <summary>The sums or balances the PDF states do not match the lines read: not reliable.</summary>
    PdfSummen,

    /// <summary>The PDF has far more pages or words than a list of bookings, or takes too long to read.</summary>
    PdfZuGross,
}

/// <summary>
/// A reason the file was refused, with where: <see cref="Zeile"/> counts the lines of the CSV from 1, <see cref="Seite"/>
/// the pages of the PDF; <see cref="Gefunden"/> is a count where it helps (the columns found), never content of the line.
/// </summary>
public sealed record BankauszugFehler(LesefehlerGrund Grund, int? Zeile = null, int? Seite = null, int? Gefunden = null);

/// <summary>
/// A statement as read: its lines in the order of the file, the IBAN it names (the PDF prints it; the CSV only in its
/// file name, which is not read), the days its lines span and, for the PDF, what it states to compare with.
/// Either <see cref="Fehler"/> is empty and the lines are complete, or nothing is taken.
/// </summary>
public sealed record Bankauszug(
    BankauszugArt Art,
    string? Iban,
    IReadOnlyList<Bankzeile> Zeilen,
    BankauszugKontrolle? Kontrolle,
    IReadOnlyList<BankauszugFehler> Fehler,
    DateOnly? ZeitraumVon = null,
    DateOnly? ZeitraumBis = null)
{
    /// <summary>The most lines one file may have; a busy account for several years fits.</summary>
    public const int MaxZeilen = 20_000;

    /// <summary>The most reasons a refusal lists; the first ones say enough.</summary>
    public const int MaxFehler = 5;

    public bool Gelesen => Fehler.Count == 0;

    public DateOnly? Von => Zeilen.Count == 0 ? null : Zeilen.Min(zeile => zeile.Buchungsdatum);

    public DateOnly? Bis => Zeilen.Count == 0 ? null : Zeilen.Max(zeile => zeile.Buchungsdatum);

    public static Bankauszug Abgelehnt(BankauszugArt art, IReadOnlyList<BankauszugFehler> fehler) => new(art, null, [], null, fehler);
}
