namespace HumerBuchhaltung.Domain.Buchhaltung;

/// <summary>
/// One side of a comparison: a Buchung, a Buchung about to be entered, or what the Belegerkennung read of a waiting Beleg.
/// Everything may be unknown except the two flags. <see cref="Brutto"/> is the total of the positions with its sign (negative
/// for a credit note of a supplier); <see cref="Zahlungsdatum"/> is set exactly when it is paid. <see cref="HatBeleg"/>: a
/// stored document proves it (a waiting Beleg is one); <see cref="HatBankzeile"/>: a line of a bank statement is assigned to
/// it, or it comes from one. <see cref="Bankzeilentexte"/> are the texts of those lines, where a Belegnummer may stand.
/// </summary>
public sealed record GeschaeftsfallSeite(
    BuchungArt? Art,
    decimal? Brutto,
    Guid? GeschaeftspartnerId,
    string? Belegnummer,
    DateOnly? Belegdatum,
    DateOnly? Zahlungsdatum,
    bool HatBeleg,
    bool HatBankzeile,
    IReadOnlyList<string>? Bankzeilentexte = null)
{
    /// <summary>The document without its payment: a Beleg, no bank line.</summary>
    public bool NurDokument => HatBeleg && !HatBankzeile;

    /// <summary>The payment without its document: paid or with a bank line, no Beleg.</summary>
    public bool NurZahlung => !HatBeleg && (HatBankzeile || Zahlungsdatum is not null);
}

/// <summary>Why two sides may be the same business case; each reason adds weight (<see cref="Geschaeftsfall"/>).</summary>
public enum GeschaeftsfallGrund
{
    /// <summary>The same gross amount to the cent; required, never enough alone.</summary>
    GleicherBetrag,

    /// <summary>The same Belegnummer as a person reads it (<see cref="Belegnummern.Gleich"/>).</summary>
    GleicheBelegnummer,

    /// <summary>The Belegnummer of one stands in the text of a bank line of the other.</summary>
    BelegnummerInBankzeile,

    GleicherPartner,

    GleichesBelegdatum,

    /// <summary>The Belegdatum at most <see cref="Geschaeftsfall.NahTage"/> days apart.</summary>
    NahesBelegdatum,

    /// <summary>The payment of one lies shortly after the Belegdatum of the other (up to two weeks, or a week before).</summary>
    ZahlungKurzDanach,

    /// <summary>The payment of one lies some weeks after the Belegdatum of the other (15 to 31 days).</summary>
    ZahlungSpaeter,

    /// <summary>They complete each other: one is the document without payment, the other the payment without document.</summary>
    ErgaenzenSich,
}

/// <summary>How sure the rule is that two sides are the same business case.</summary>
public enum GeschaeftsfallStaerke
{
    /// <summary>Worth a look when linking by hand or as a quiet hint; never stops anything.</summary>
    Moeglich,

    /// <summary>Stops a second Buchung until a person says it is something else, and appears among „Mögliche Doppelte“.</summary>
    Wahrscheinlich,

    Sicher,
}

/// <summary>The outcome of a comparison: how sure, the points behind it, and the reasons, <see cref="GeschaeftsfallGrund.GleicherBetrag"/> first.</summary>
public sealed record GeschaeftsfallVergleich(GeschaeftsfallStaerke Staerke, int Punkte, IReadOnlyList<GeschaeftsfallGrund> Gruende);

/// <summary>
/// The one rule for „the same business case“ (docs/DOPPELTE.md): whether a Buchung, a Buchung about to be entered or a waiting
/// Beleg may stand for the same business case as another, and why. Pure: it reads nothing and knows no day of its own.
/// </summary>
/// <remarks>
/// <para>
/// Required: a gross amount that is not zero and the same to the cent (with its sign when both say their Art; otherwise its
/// absolute value), the same Art where both know it. Never the same: two that both have their own bank line (two payments,
/// a monthly fee), and two with known different partners unless the Belegnummer is the same. One exception to the amount:
/// the same partner with the same Belegnummer is the same document even with another or an unknown amount – likely, with
/// these two reasons only, and <see cref="GeschaeftsfallGrund.GleicherBetrag"/> missing.
/// </para>
/// <para>
/// Weight: same Belegnummer 60, the Belegnummer in a bank line of the other 50 (not both), same partner 25, same Belegdatum 20
/// or up to three days apart 10, payment up to 14 days after the other's Belegdatum (or up to 7 days before) 20 or 15 to 31
/// days after 10, they complete each other 30. Sure from 90, likely from 70, possible from 45; below that nothing. So the
/// document and the bank Buchung of the same bill paid within two weeks are likely; a monthly fee of the same partner paid a
/// month later, with another number, stays possible at most.
/// </para>
/// </remarks>
public static class Geschaeftsfall
{
    public const int PunkteGleicheBelegnummer = 60;
    public const int PunkteBelegnummerInBankzeile = 50;
    public const int PunkteGleicherPartner = 25;
    public const int PunkteGleichesBelegdatum = 20;
    public const int PunkteNahesBelegdatum = 10;
    public const int PunkteZahlungKurzDanach = 20;
    public const int PunkteZahlungSpaeter = 10;
    public const int PunkteErgaenzenSich = 30;

    public const int AbSicher = 90;
    public const int AbWahrscheinlich = 70;
    public const int AbMoeglich = 45;

    /// <summary>Belegdatum this many days apart still counts as near.</summary>
    public const int NahTage = 3;

    /// <summary>Paid up to this many days after the Belegdatum: shortly after.</summary>
    public const int KurzDanachTage = 14;

    /// <summary>Paid up to this many days before the Belegdatum still fits (an invoice written after an online payment).</summary>
    public const int VorherTage = 7;

    /// <summary>Paid up to this many days after the Belegdatum: some weeks later.</summary>
    public const int SpaeterTage = 31;

    /// <summary>Whether <paramref name="eine"/> and <paramref name="andere"/> may be the same business case; null when not.</summary>
    public static GeschaeftsfallVergleich? Vergleichen(GeschaeftsfallSeite eine, GeschaeftsfallSeite andere)
    {
        ArgumentNullException.ThrowIfNull(eine);
        ArgumentNullException.ThrowIfNull(andere);

        // Two lines of the account are two payments, whatever else they share (a monthly fee).
        if ((eine.Art is { } art && andere.Art is { } other && art != other) || (eine.HatBankzeile && andere.HatBankzeile))
        {
            return null;
        }

        var gleicheNummer = Belegnummern.Gleich(eine.Belegnummer, andere.Belegnummer);
        if (!GleicherBetrag(eine, andere))
        {
            // The same document of the same partner stays the same document when an amount was typed differently or is not
            // known yet: likely, so that it is stopped and shown; merged only once the amounts agree.
            return gleicheNummer && eine.GeschaeftspartnerId is { } partnerId && partnerId == andere.GeschaeftspartnerId
                ? new GeschaeftsfallVergleich(
                    GeschaeftsfallStaerke.Wahrscheinlich,
                    PunkteGleicheBelegnummer + PunkteGleicherPartner,
                    [GeschaeftsfallGrund.GleicheBelegnummer, GeschaeftsfallGrund.GleicherPartner])
                : null;
        }

        if (eine.GeschaeftspartnerId is { } partner && andere.GeschaeftspartnerId is { } anderer && partner != anderer && !gleicheNummer)
        {
            return null;
        }

        var gruende = new List<GeschaeftsfallGrund> { GeschaeftsfallGrund.GleicherBetrag };
        var punkte = 0;
        void Add(GeschaeftsfallGrund grund, int wert)
        {
            gruende.Add(grund);
            punkte += wert;
        }

        if (gleicheNummer)
        {
            Add(GeschaeftsfallGrund.GleicheBelegnummer, PunkteGleicheBelegnummer);
        }
        else if (NummerInBankzeile(eine, andere) || NummerInBankzeile(andere, eine))
        {
            Add(GeschaeftsfallGrund.BelegnummerInBankzeile, PunkteBelegnummerInBankzeile);
        }

        if (eine.GeschaeftspartnerId is not null && eine.GeschaeftspartnerId == andere.GeschaeftspartnerId)
        {
            Add(GeschaeftsfallGrund.GleicherPartner, PunkteGleicherPartner);
        }

        if (eine.Belegdatum is { } tag && andere.Belegdatum is { } andererTag)
        {
            var abstand = Math.Abs(tag.DayNumber - andererTag.DayNumber);
            if (abstand == 0)
            {
                Add(GeschaeftsfallGrund.GleichesBelegdatum, PunkteGleichesBelegdatum);
            }
            else if (abstand <= NahTage)
            {
                Add(GeschaeftsfallGrund.NahesBelegdatum, PunkteNahesBelegdatum);
            }
        }

        switch (Zahlung(eine, andere))
        {
            case GeschaeftsfallGrund.ZahlungKurzDanach:
                Add(GeschaeftsfallGrund.ZahlungKurzDanach, PunkteZahlungKurzDanach);
                break;
            case GeschaeftsfallGrund.ZahlungSpaeter:
                Add(GeschaeftsfallGrund.ZahlungSpaeter, PunkteZahlungSpaeter);
                break;
        }

        if ((eine.NurDokument && andere.NurZahlung) || (eine.NurZahlung && andere.NurDokument))
        {
            Add(GeschaeftsfallGrund.ErgaenzenSich, PunkteErgaenzenSich);
        }

        GeschaeftsfallStaerke? staerke = punkte >= AbSicher ? GeschaeftsfallStaerke.Sicher
            : punkte >= AbWahrscheinlich ? GeschaeftsfallStaerke.Wahrscheinlich
            : punkte >= AbMoeglich ? GeschaeftsfallStaerke.Moeglich
            : null;
        return staerke is { } found ? new GeschaeftsfallVergleich(found, punkte, gruende) : null;
    }

    /// <summary>
    /// Which of two sides of one business case should stay when they become one: the one with the document's data (its Beleg,
    /// the positions typed from it), else the one without a bank line, else the first. True for <paramref name="eine"/>.
    /// </summary>
    public static bool ErsteBleibt(GeschaeftsfallSeite eine, GeschaeftsfallSeite andere)
    {
        ArgumentNullException.ThrowIfNull(eine);
        ArgumentNullException.ThrowIfNull(andere);
        if (eine.HatBeleg != andere.HatBeleg)
        {
            return eine.HatBeleg;
        }

        return eine.HatBankzeile == andere.HatBankzeile || !eine.HatBankzeile;
    }

    private static bool GleicherBetrag(GeschaeftsfallSeite eine, GeschaeftsfallSeite andere)
    {
        if (eine.Brutto is not { } betrag || andere.Brutto is not { } anderer || betrag == 0m)
        {
            return false;
        }

        // Both say their Art: an Ausgabe of -48 is a credit note, one of 48 a purchase – never the same.
        return eine.Art is not null && andere.Art is not null ? betrag == anderer : Math.Abs(betrag) == Math.Abs(anderer);
    }

    private static bool NummerInBankzeile(GeschaeftsfallSeite nummer, GeschaeftsfallSeite bank) =>
        (bank.Bankzeilentexte ?? []).Any(text => Belegnummern.ImText(nummer.Belegnummer, text));

    /// <summary>How the payment of one fits the Belegdatum of the other, the better of both directions; null when it does not.</summary>
    private static GeschaeftsfallGrund? Zahlung(GeschaeftsfallSeite eine, GeschaeftsfallSeite andere)
    {
        var beste = Passt(eine.Zahlungsdatum, andere.Belegdatum);
        var umgekehrt = Passt(andere.Zahlungsdatum, eine.Belegdatum);
        return beste == GeschaeftsfallGrund.ZahlungKurzDanach || umgekehrt == GeschaeftsfallGrund.ZahlungKurzDanach
            ? GeschaeftsfallGrund.ZahlungKurzDanach
            : beste ?? umgekehrt;

        static GeschaeftsfallGrund? Passt(DateOnly? zahlung, DateOnly? beleg)
        {
            if (zahlung is not { } bezahlt || beleg is not { } datiert)
            {
                return null;
            }

            var tage = bezahlt.DayNumber - datiert.DayNumber;
            return tage is >= -VorherTage and <= KurzDanachTage ? GeschaeftsfallGrund.ZahlungKurzDanach
                : tage is > KurzDanachTage and <= SpaeterTage ? GeschaeftsfallGrund.ZahlungSpaeter
                : null;
        }
    }
}
