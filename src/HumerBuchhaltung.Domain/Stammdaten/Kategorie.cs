namespace HumerBuchhaltung.Domain.Stammdaten;

public enum KategorieKind
{
    Einnahme,
    Ausgabe,
}

/// <summary>Where a Kategorie ends up in a tax form of one year, for example E 6a, Kennzahl 9040, in 2026.</summary>
public sealed record KennzahlZuordnung(int Jahr, string Formular, string Kennzahl)
{
    public override string ToString() => $"{Jahr}: {Formular} {Kennzahl}";
}

/// <summary>
/// The line of the Einnahmen-Ausgaben-Rechnung a Kategorie feeds in one year, by the stable code of an
/// <see cref="Regelwerk.Auswertungszeile"/> of that year's rule set, for example 2026: Erloese.
/// </summary>
public sealed record AuswertungszeileZuordnung(int Jahr, string Zeile)
{
    public override string ToString() => $"{Jahr}: {Zeile}";
}

/// <summary>
/// A Kategorie as entered. The fields after <see cref="Note"/> came later and are optional, so that
/// older seed files and callers stay valid; omitted, they mean "no line", "not entered" and so on.
/// </summary>
public sealed record KategorieData(
    string? Name,
    KategorieKind? Kind,
    bool IsActive,
    int SortOrder,
    IReadOnlyList<KennzahlZuordnung>? Kennzahlen,
    string? Note,
    bool NichtAnsetzbar = false,
    string? Hinweis = null,
    IReadOnlyList<AuswertungszeileZuordnung>? Auswertungszeilen = null,
    bool RegelmaessigWiederkehrend = false,
    string? NichtAnsetzbareKostenart = null,
    string? VeranlagungZeile = null,
    decimal? UeblicherPrivatanteilProzent = null);

/// <summary>
/// What an Einnahme or Ausgabe is about ("Netzkosten", "Einspeisung"). Buchungen are sorted
/// by Kategorie, and each Kategorie says into which Kennzahl of which form, and into which line
/// of the Einnahmen-Ausgaben-Rechnung, it goes per year.
/// </summary>
public sealed class Kategorie : IStammdaten<Kategorie, KategorieData>
{
    /// <summary>Longest code of a <see cref="Regelwerk.NichtAnsetzbareKostenart"/> that can be stored.</summary>
    public const int KostenartCodeMaxLength = 40;

    private Kategorie()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public KategorieKind Kind { get; private set; }

    public bool IsActive { get; private set; }

    public int SortOrder { get; private set; }

    public IReadOnlyList<KennzahlZuordnung> Kennzahlen { get; private set; } = [];

    public string? Note { get; private set; }

    /// <summary>
    /// Such costs are not entered in these books at all, for example own work of the partners.
    /// The Kategorie exists so that whoever looks for it learns why (<see cref="Hinweis"/>); a
    /// Buchung with it is refused by the service.
    /// </summary>
    public bool NichtAnsetzbar { get; private set; }

    /// <summary>Shown when the Kategorie is chosen, for example why it is not entered.</summary>
    public string? Hinweis { get; private set; }

    /// <summary>
    /// The line of the Einnahmen-Ausgaben-Rechnung per year, at most one per year. A year without an
    /// entry is allowed; the evaluation reports such a Kategorie as „nicht zugeordnet“.
    /// </summary>
    public IReadOnlyList<AuswertungszeileZuordnung> Auswertungszeilen { get; private set; } = [];

    /// <summary>
    /// Regelmäßig wiederkehrende Einnahmen or Ausgaben (§ 19 Abs. 1 Z 1 and Abs. 2 EStG): paid within
    /// <see cref="Regelwerk.Periodenzuordnung.KurzeZeitTage"/> days around the turn of the year, they count in
    /// the year they belong to (<see cref="Regelwerk.Periodenzuordnung.EinnahmenAusgabenJahr"/>). Off by default,
    /// which is how these books are kept: every payment counts in the year it is made.
    /// </summary>
    /// <remarks>
    /// On the Kategorie and not on the Vorlage, because the Einnahmen-Ausgaben-Rechnung works on the
    /// Positionen of Buchungen, each of which has a Kategorie, while a Buchung does not remember the
    /// Vorlage it came from (and many regular payments are entered without one).
    /// </remarks>
    public bool RegelmaessigWiederkehrend { get; private set; }

    /// <summary>
    /// For a Kategorie that is <see cref="NichtAnsetzbar"/>: the general kind of cost from the rule set it
    /// stands for (<see cref="Regelwerk.NichtAnsetzbareKostenart.Code"/>), whose hint is shown when
    /// <see cref="Hinweis"/> is empty. Null for a kind of cost the Mandant keeps a list of on its own; such a
    /// Kategorie brings its own <see cref="Hinweis"/>.
    /// </summary>
    public string? NichtAnsetzbareKostenart { get; private set; }

    /// <summary>
    /// The line of the Arbeitnehmerveranlagung a Buchung with this Kategorie counts in, for every year (the Kennzahl of the
    /// line hangs on the year, the line does not); null for a Kategorie that does not count there. An Einnahme in a line of
    /// expenses is a refund; in <see cref="Regelwerk.VeranlagungZeile.Nebeneinkuenfte"/> both sides count.
    /// </summary>
    public Regelwerk.VeranlagungZeile? VeranlagungZeile { get; private set; }

    /// <summary>
    /// The private share in percent a position of an Ausgabe with this Kategorie usually has (office supplies also used
    /// privately, for example 40 %); null when there is none. Only a proposal the Buchung form fills in: it changes no
    /// calculation and no stored Buchung, whose positions carry their own share. Only for a Kategorie of kind Ausgabe,
    /// because an Einnahme has no private share.
    /// </summary>
    public decimal? UeblicherPrivatanteilProzent { get; private set; }

    public string DisplayLabel => Name;

    /// <summary>Einnahmen before Ausgaben, then by the chosen order, then by name.</summary>
    public string SortKey => $"{(int)Kind}{SortOrder:D6}{Name}";

    public static IReadOnlyList<FieldError> Validate(KategorieData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var check = new Checker()
            .Required("name", data.Name, Limits.Name)
            .Defined("kind", data.Kind)
            .Range("sortOrder", data.SortOrder, 0, 100_000)
            .Optional("note", data.Note, Limits.Note)
            .Optional("hinweis", data.Hinweis, Limits.Note);

        var kennzahlen = data.Kennzahlen ?? [];
        foreach (var kennzahl in kennzahlen)
        {
            check.Year("kennzahlen", kennzahl.Jahr)
                .Required("kennzahlen", kennzahl.Formular, 20)
                .Required("kennzahlen", kennzahl.Kennzahl, 10);
        }

        // One form of one year gets a Kategorie into one Kennzahl only.
        if (kennzahlen.GroupBy(kennzahl => (kennzahl.Jahr, Formular: Checker.Clean(kennzahl.Formular))).Any(group => group.Count() > 1))
        {
            check.Add("kennzahlen", FieldErrorCode.Duplicate);
        }

        CheckAuswertungszeilen(data, check);
        CheckNichtAnsetzbar(data, check);
        CheckVeranlagungZeile(data, check);
        CheckUeblicherPrivatanteil(data, check);
        return check.Errors;
    }

    /// <summary>0 to 100 with at most two decimals, and only for an Ausgabe: an Einnahme has no private share.</summary>
    private static void CheckUeblicherPrivatanteil(KategorieData data, Checker check)
    {
        const string Field = "ueblicherPrivatanteilProzent";
        if (data.UeblicherPrivatanteilProzent is null)
        {
            return;
        }

        check.Percent(Field, data.UeblicherPrivatanteilProzent);
        if (data.Kind is KategorieKind.Einnahme)
        {
            check.Add(Field, FieldErrorCode.Inconsistent);
        }
    }

    /// <summary>The code of a line of the Veranlagung, exactly as the enum names it; a Kategorie that is not entered feeds none.</summary>
    private static void CheckVeranlagungZeile(KategorieData data, Checker check)
    {
        const string Field = "veranlagungZeile";
        if (Checker.Clean(data.VeranlagungZeile) is not { } code)
        {
            return;
        }

        if (!Regelwerk.VeranlagungZeilen.TryParse(code, out _))
        {
            check.Add(Field, FieldErrorCode.InvalidValue);
        }
        else if (data.NichtAnsetzbar)
        {
            check.Add(Field, FieldErrorCode.Inconsistent);
        }
    }

    /// <summary>Each entry names a year with a rule set and a line of that year on the same side as the Kategorie.</summary>
    private static void CheckAuswertungszeilen(KategorieData data, Checker check)
    {
        const string Field = "auswertungszeilen";
        var zeilen = data.Auswertungszeilen ?? [];
        foreach (var entry in zeilen)
        {
            if (entry is null || Checker.Clean(entry.Zeile) is not { } code)
            {
                check.Add(Field, FieldErrorCode.Required);
            }
            else if (!Regelwerk.Regelwerke.Exists(entry.Jahr))
            {
                check.Add(Field, FieldErrorCode.NoRegelwerk);
            }
            else if (data.Kind is { } kind && !Regelwerk.Regelwerke.ForJahr(entry.Jahr).Gliederung.Accepts(kind, code))
            {
                check.Add(Field, FieldErrorCode.NotInRegelwerk);
            }
        }

        if (zeilen.Where(entry => entry is not null).GroupBy(entry => entry.Jahr).Any(group => group.Count() > 1))
        {
            check.Add(Field, FieldErrorCode.Duplicate);
        }

        // Nothing is booked on a Kategorie that is not entered, so it feeds no line.
        if (data.NichtAnsetzbar && zeilen.Count > 0)
        {
            check.Add(Field, FieldErrorCode.Inconsistent);
        }
    }

    private static void CheckNichtAnsetzbar(KategorieData data, Checker check)
    {
        var code = Checker.Clean(data.NichtAnsetzbareKostenart);
        if (code is not null && !data.NichtAnsetzbar)
        {
            check.Add("nichtAnsetzbareKostenart", FieldErrorCode.Inconsistent);
        }
        else if (code is not null && !IsKnownKostenart(code))
        {
            check.Add("nichtAnsetzbareKostenart", FieldErrorCode.NotInRegelwerk);
        }

        if (!data.NichtAnsetzbar)
        {
            return;
        }

        // Kinds of cost that are not entered are costs; an Einnahme is always entered.
        if (data.Kind is KategorieKind.Einnahme)
        {
            check.Add("nichtAnsetzbar", FieldErrorCode.Inconsistent);
        }

        // Whoever looks for such a Kategorie must learn why it is not entered: from the rule set or from the hint.
        if (code is null && Checker.Clean(data.Hinweis) is null)
        {
            check.Add("hinweis", FieldErrorCode.Required);
        }
    }

    /// <summary>Codes are stable across years; one known in any year's rule set is accepted.</summary>
    private static bool IsKnownKostenart(string code) =>
        code.Length <= KostenartCodeMaxLength
        && Regelwerk.Regelwerke.Jahre.Any(jahr => Regelwerk.Regelwerke.ForJahr(jahr).TryGetNichtAnsetzbareKostenart(code, out _));

    public static IReadOnlyList<Reference> References(KategorieData data) => [];

    public static Kategorie Create(Guid id, Guid mandantId, KategorieData data)
    {
        var category = new Kategorie { Id = id, MandantId = mandantId };
        category.Apply(data);
        return category;
    }

    public void Apply(KategorieData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Name = Checker.Clean(data.Name) ?? string.Empty;
        Kind = data.Kind!.Value;
        IsActive = data.IsActive;
        SortOrder = data.SortOrder;
        Kennzahlen =
        [
            .. (data.Kennzahlen ?? [])
                .Select(kennzahl => new KennzahlZuordnung(kennzahl.Jahr, kennzahl.Formular.Trim(), kennzahl.Kennzahl.Trim()))
                .OrderBy(kennzahl => kennzahl.Jahr)
                .ThenBy(kennzahl => kennzahl.Formular, StringComparer.Ordinal),
        ];
        Note = Checker.Clean(data.Note);
        NichtAnsetzbar = data.NichtAnsetzbar;
        Hinweis = Checker.Clean(data.Hinweis);
        Auswertungszeilen =
        [
            .. (data.Auswertungszeilen ?? [])
                .Select(entry => new AuswertungszeileZuordnung(entry.Jahr, entry.Zeile.Trim()))
                .OrderBy(entry => entry.Jahr),
        ];
        RegelmaessigWiederkehrend = data.RegelmaessigWiederkehrend;
        NichtAnsetzbareKostenart = Checker.Clean(data.NichtAnsetzbareKostenart);
        VeranlagungZeile = Regelwerk.VeranlagungZeilen.TryParse(data.VeranlagungZeile, out var zeile) ? zeile : null;
        UeblicherPrivatanteilProzent = data.UeblicherPrivatanteilProzent;
    }

    /// <summary>The line this Kategorie feeds in <paramref name="jahr"/>, or null when it is not assigned for that year.</summary>
    public string? AuswertungszeileFor(int jahr) => Auswertungszeilen.FirstOrDefault(entry => entry.Jahr == jahr)?.Zeile;

    public KategorieData ToData() =>
        new(Name, Kind, IsActive, SortOrder, Kennzahlen, Note, NichtAnsetzbar, Hinweis, Auswertungszeilen, RegelmaessigWiederkehrend, NichtAnsetzbareKostenart, VeranlagungZeile?.ToString(), UeblicherPrivatanteilProzent);
}
