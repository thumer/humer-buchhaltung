using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Anlagenverzeichnis;

/// <summary>
/// How a Wirtschaftsgut taken over from earlier books starts in these: its book value on the
/// cut-off day (always a 31.12.) and the depreciation used up to then. Book value plus
/// depreciation used is the cost of acquisition, to the cent.
/// </summary>
public sealed record UebernahmeData(DateOnly? Stichtag, decimal? Buchwert, decimal? AfaBisher)
{
    /// <summary>
    /// A takeover from what the old sheet shows: the book value on the cut-off day. The depreciation
    /// used up to then is what is missing to the cost; it stays empty while cost or book value is
    /// missing, so that the check names the field that is.
    /// </summary>
    public static UebernahmeData MitBuchwert(DateOnly? stichtag, decimal? buchwert, decimal? anschaffungskosten) =>
        new(stichtag, buchwert, buchwert is { } wert && anschaffungskosten is { } kosten ? kosten - wert : null);
}

public sealed record WirtschaftsgutData(
    string? Bezeichnung,
    Guid? TechnischeAnlageId,
    Guid? LieferantId,
    DateOnly? Anschaffungsdatum,
    DateOnly? Inbetriebnahme,
    decimal? Anschaffungskosten,
    int? NutzungsdauerJahre,
    Guid? BuchungId,
    UebernahmeData? Uebernahme,
    string? Note,
    decimal? PrivatanteilProzent = null,
    string? VeranlagungZeile = null);

public enum AbgangArt
{
    Verkauf,

    /// <summary>Scrapped or destroyed.</summary>
    Ausscheiden,

    /// <summary>Taken into private use.</summary>
    Entnahme,
}

/// <summary>How a Wirtschaftsgut left the business. <c>Erloes</c> is the sale price, or the value on withdrawal.</summary>
public sealed record AbgangData(DateOnly? Datum, AbgangArt? Art, decimal? Erloes, Guid? BuchungId);

/// <summary>
/// An entry of the asset register: something bought for the business that is depreciated over
/// several years, for example the trackers of a PV plant or an inverter. Only the facts are
/// stored; the depreciation plan is calculated from them every time.
/// </summary>
/// <remarks>
/// The business starts in these books on 01.01.2026: what it owned before comes in with an
/// <see cref="UebernahmeData"/> as of 31.12.2025.
/// </remarks>
public sealed class Wirtschaftsgut : IBuchhaltungsdaten
{
    public const int MaxNutzungsdauerJahre = 100;

    private Wirtschaftsgut()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public string Bezeichnung { get; private set; } = string.Empty;

    public Guid? TechnischeAnlageId { get; private set; }

    /// <summary>The Geschäftspartner it was bought from.</summary>
    public Guid? LieferantId { get; private set; }

    public DateOnly? Anschaffungsdatum { get; private set; }

    /// <summary>The day it was put into operation; depreciation starts in this year (Halbjahresregel).</summary>
    public DateOnly Inbetriebnahme { get; private set; }

    public decimal Anschaffungskosten { get; private set; }

    public int NutzungsdauerJahre { get; private set; }

    /// <summary>The Buchung of the purchase, when it was booked in these books.</summary>
    public Guid? BuchungId { get; private set; }

    public DateOnly? UebernahmeStichtag { get; private set; }

    public decimal? UebernahmeBuchwert { get; private set; }

    /// <summary>Depreciation used up to and including <see cref="UebernahmeStichtag"/>.</summary>
    public decimal? UebernahmeAfaBisher { get; private set; }

    public DateOnly? AbgangDatum { get; private set; }

    public AbgangArt? AbgangArt { get; private set; }

    public decimal? AbgangErloes { get; private set; }

    /// <summary>The Buchung of the sale proceeds, if there is one.</summary>
    public Guid? AbgangBuchungId { get; private set; }

    public string? Note { get; private set; }

    /// <summary>
    /// For work equipment of an Arbeitnehmerveranlagung (<see cref="VeranlagungZeile"/>): the private share of its use in
    /// percent, which is not deducted. 0 for everything else; the books of a business do not read it.
    /// </summary>
    public decimal PrivatanteilProzent { get; private set; }

    /// <summary>
    /// The line of the Arbeitnehmerveranlagung the Wirtschaftsgut is work equipment of (digital, other or ergonomic furniture),
    /// or null. The Einnahmen-Ausgaben-Rechnung and the Anlagenverzeichnis do not read it.
    /// </summary>
    public Regelwerk.VeranlagungZeile? VeranlagungZeile { get; private set; }

    /// <summary>Grows with every change; a save based on an older version is refused.</summary>
    public int Version { get; private set; }

    public bool IsDisposed => AbgangDatum is not null;

    public string DisplayLabel => Bezeichnung;

    public static IReadOnlyList<FieldError> Validate(WirtschaftsgutData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var check = new Checker()
            .Required("bezeichnung", data.Bezeichnung, Limits.Text)
            .Day("anschaffungsdatum", data.Anschaffungsdatum, required: false)
            .Day("inbetriebnahme", data.Inbetriebnahme, required: true)
            .Money("anschaffungskosten", data.Anschaffungskosten, required: true)
            .Given("nutzungsdauerJahre", data.NutzungsdauerJahre)
            .Optional("note", data.Note, Limits.Note);

        if (data.Anschaffungskosten is <= 0)
        {
            check.Add("anschaffungskosten", FieldErrorCode.OutOfRange);
        }

        if (data.NutzungsdauerJahre is { } years && (years < 1 || years > MaxNutzungsdauerJahre))
        {
            check.Add("nutzungsdauerJahre", FieldErrorCode.OutOfRange);
        }

        if (data is { Anschaffungsdatum: { } bought, Inbetriebnahme: { } started } && bought > started)
        {
            check.Add("anschaffungsdatum", FieldErrorCode.Inconsistent);
        }

        if (data.Uebernahme is { } uebernahme)
        {
            check.Day("uebernahme.stichtag", uebernahme.Stichtag, required: true)
                .Money("uebernahme.buchwert", uebernahme.Buchwert, required: true)
                .Money("uebernahme.afaBisher", uebernahme.AfaBisher, required: true);
            if (uebernahme.Buchwert is < 0)
            {
                check.Add("uebernahme.buchwert", FieldErrorCode.OutOfRange);
            }

            if (uebernahme.AfaBisher is < 0)
            {
                check.Add("uebernahme.afaBisher", FieldErrorCode.OutOfRange);
            }

            if (uebernahme is { Buchwert: { } buchwert, AfaBisher: { } afa } && data.Anschaffungskosten is { } kosten && buchwert + afa != kosten)
            {
                check.Add("uebernahme.buchwert", FieldErrorCode.Inconsistent);
            }

            if (uebernahme.Stichtag is { } stichtag && data.Inbetriebnahme is { } inBetrieb && stichtag < inBetrieb)
            {
                check.Add("uebernahme.stichtag", FieldErrorCode.Inconsistent);
            }
            else if (uebernahme.Stichtag is { } tag && (tag.Month != 12 || tag.Day != 31))
            {
                // The books close with the calendar year; the plan continues from a year's end.
                check.Add("uebernahme.stichtag", FieldErrorCode.InvalidValue);
            }
        }

        CheckVeranlagung(data, check);
        return check.Errors;
    }

    /// <summary>
    /// Work equipment of the Veranlagung: a line for equipment, a private share only with such a line, and no furniture taken
    /// over from earlier years, because furniture is not depreciated (§ 16 Abs. 1 Z 7a EStG) and its carry-forward is entered
    /// per year instead.
    /// </summary>
    private static void CheckVeranlagung(WirtschaftsgutData data, Checker check)
    {
        check.Percent("privatanteilProzent", data.PrivatanteilProzent);
        if (Checker.Clean(data.VeranlagungZeile) is not { } code)
        {
            if (data.PrivatanteilProzent is > 0m)
            {
                check.Add("privatanteilProzent", FieldErrorCode.Inconsistent);
            }

            return;
        }

        if (!Regelwerk.VeranlagungZeilen.TryParse(code, out var zeile) || !Regelwerk.VeranlagungZeilen.Arbeitsmittel.Contains(zeile))
        {
            check.Add("veranlagungZeile", FieldErrorCode.InvalidValue);
        }
        else if (zeile == Regelwerk.VeranlagungZeile.ErgonomischesMobiliar && data.Uebernahme is not null)
        {
            check.Add("veranlagungZeile", FieldErrorCode.Inconsistent);
        }
    }

    public static IReadOnlyList<Reference> References(WirtschaftsgutData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var references = new List<Reference>();
        if (data.TechnischeAnlageId is { } anlageId)
        {
            references.Add(new Reference("technischeAnlageId", typeof(TechnischeAnlage), anlageId));
        }

        if (data.LieferantId is { } lieferantId)
        {
            references.Add(new Reference("lieferantId", typeof(Geschaeftspartner), lieferantId));
        }

        if (data.BuchungId is { } buchungId)
        {
            references.Add(new Reference("buchungId", typeof(Buchung), buchungId));
        }

        return references;
    }

    public static Wirtschaftsgut Create(Guid id, Guid mandantId, WirtschaftsgutData data)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty)
        {
            throw new ArgumentException("A Wirtschaftsgut needs its ID and its Mandant.", nameof(id));
        }

        var wirtschaftsgut = new Wirtschaftsgut { Id = id, MandantId = mandantId };
        wirtschaftsgut.Change(data);
        wirtschaftsgut.Version = 0;
        return wirtschaftsgut;
    }

    /// <summary>Corrects what was entered. A disposal must still fit the new data.</summary>
    public void Change(WirtschaftsgutData data)
    {
        ThrowIfInvalid(Validate(data));
        var inBetrieb = data.Inbetriebnahme!.Value;
        if (AbgangDatum is { } abgang && (abgang < inBetrieb || abgang <= data.Uebernahme?.Stichtag))
        {
            throw new ArgumentException("The Wirtschaftsgut left the business before the new dates; take the disposal back first.", nameof(data));
        }

        Bezeichnung = Checker.Clean(data.Bezeichnung)!;
        TechnischeAnlageId = data.TechnischeAnlageId;
        LieferantId = data.LieferantId;
        Anschaffungsdatum = data.Anschaffungsdatum;
        Inbetriebnahme = inBetrieb;
        Anschaffungskosten = data.Anschaffungskosten!.Value;
        NutzungsdauerJahre = data.NutzungsdauerJahre!.Value;
        BuchungId = data.BuchungId;
        UebernahmeStichtag = data.Uebernahme?.Stichtag;
        UebernahmeBuchwert = data.Uebernahme?.Buchwert;
        UebernahmeAfaBisher = data.Uebernahme?.AfaBisher;
        Note = Checker.Clean(data.Note);
        PrivatanteilProzent = data.PrivatanteilProzent ?? 0m;
        VeranlagungZeile = Regelwerk.VeranlagungZeilen.TryParse(data.VeranlagungZeile, out var zeile) ? zeile : null;
        Version++;
    }

    public static IReadOnlyList<FieldError> ValidateAbgang(AbgangData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var check = new Checker()
            .Day("datum", data.Datum, required: true)
            .Defined("art", data.Art)
            .Money("erloes", data.Erloes, required: false);
        if (data.Erloes is < 0)
        {
            check.Add("erloes", FieldErrorCode.OutOfRange);
        }

        return check.Errors;
    }

    /// <summary>Records that the Wirtschaftsgut left the business. Its remaining book value goes with it.</summary>
    public void RecordAbgang(AbgangData data)
    {
        if (IsDisposed)
        {
            throw new RuleViolationException(RuleViolation.WirtschaftsgutDisposed, "The Wirtschaftsgut has left the business already.");
        }

        ThrowIfInvalid(ValidateAbgang(data));
        var datum = data.Datum!.Value;
        if (datum < Inbetriebnahme || datum <= UebernahmeStichtag)
        {
            throw new ArgumentException("A Wirtschaftsgut leaves the business after it was put into operation and taken over.", nameof(data));
        }

        AbgangDatum = datum;
        AbgangArt = data.Art!.Value;
        AbgangErloes = data.Erloes;
        AbgangBuchungId = data.BuchungId;
        Version++;
    }

    /// <summary>Takes a recorded disposal back, for example one entered by mistake.</summary>
    public void RevokeAbgang()
    {
        if (!IsDisposed)
        {
            throw new RuleViolationException(RuleViolation.WirtschaftsgutNotDisposed, "The Wirtschaftsgut has not left the business.");
        }

        AbgangDatum = null;
        AbgangArt = null;
        AbgangErloes = null;
        AbgangBuchungId = null;
        Version++;
    }

    /// <summary>What the depreciation plan of this Wirtschaftsgut is calculated from.</summary>
    public AbschreibungInput ToAbschreibungInput() => AbschreibungInputFor(ToData(), AbgangDatum);

    /// <summary>
    /// What the depreciation plan is calculated from, for data that passed <see cref="Validate"/> and
    /// an Abgang on <paramref name="abgangDatum"/>, if any: the plan of a change before it is made.
    /// </summary>
    public static AbschreibungInput AbschreibungInputFor(WirtschaftsgutData data, DateOnly? abgangDatum)
    {
        ArgumentNullException.ThrowIfNull(data);
        ThrowIfInvalid(Validate(data));
        var bestand = data.Uebernahme is { Stichtag: { } stichtag, Buchwert: { } buchwert } ? new Anfangsbestand(stichtag.Year, buchwert) : null;
        return new AbschreibungInput(data.Anschaffungskosten!.Value, data.Inbetriebnahme!.Value, data.NutzungsdauerJahre!.Value, bestand, abgangDatum);
    }

    /// <summary>The input this Wirtschaftsgut stands for; a private share only with a line of the Veranlagung, as entered.</summary>
    public WirtschaftsgutData ToData() =>
        new(
            Bezeichnung,
            TechnischeAnlageId,
            LieferantId,
            Anschaffungsdatum,
            Inbetriebnahme,
            Anschaffungskosten,
            NutzungsdauerJahre,
            BuchungId,
            UebernahmeStichtag is null ? null : new UebernahmeData(UebernahmeStichtag, UebernahmeBuchwert, UebernahmeAfaBisher),
            Note,
            VeranlagungZeile is null ? null : PrivatanteilProzent,
            VeranlagungZeile?.ToString());

    private static void ThrowIfInvalid(IReadOnlyList<FieldError> errors)
    {
        if (errors.Count > 0)
        {
            throw new ArgumentException(
                $"The Wirtschaftsgut is not valid ({string.Join(", ", errors.Select(error => $"{error.Field}: {error.Code}"))}); check the input with Validate first.");
        }
    }
}
