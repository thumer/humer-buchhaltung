using System.Globalization;
using System.Text;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Money;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Belege;

/// <summary>What the mapping rules know about the open Mandant: its own name and UID, and the Stammdaten a Buchung refers to.</summary>
public sealed record ErkennungsKontext(
    string? MandantName,
    string? MandantUid,
    IReadOnlyList<ErkennungsPartner> Partner,
    IReadOnlyList<ErkennungsKategorie> Kategorien,
    IReadOnlyList<ErkennungsAnlage> Anlagen,
    Herkunft BelegHerkunft);

public sealed record ErkennungsPartner(Guid Id, string Name, string? Uid, Guid? DefaultKategorieId, string? DefaultSteuerschluessel);

public sealed record ErkennungsKategorie(Guid Id, string Name, KategorieKind Kind, bool Aktiv, bool NichtAnsetzbar);

/// <summary>A technical plant with its site (name and street) and the numbers of its metering points.</summary>
public sealed record ErkennungsAnlage(Guid Id, string Name, Guid StandortId, string StandortName, string? StandortStrasse, IReadOnlyList<string> Zaehlpunkte);

/// <summary>
/// The rules that turn what a service read off a Beleg (<see cref="ErkannterBeleg"/>) into a prepared
/// Buchung. Pure and deterministic: no database, no clock, no service. The guiding rule is that
/// anything uncertain stays empty and is named, rather than guessed.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><b>Art and partner:</b> a Gutschrift of a customer is an Einnahme from its issuer; a document
/// issued by the Mandant itself is an Einnahme from its recipient; everything else is an Ausgabe to its
/// issuer. The partner is matched within the Mandant by UID, then by normalised name, and only when
/// exactly one fits. A partner is never created; where none fits, what was read of it is handed on as a proposal
/// (<see cref="PartnerVorschlagRegeln"/>).</item>
/// <item><b>Kategorie</b> is the partner's usual one, if it fits the Art.</item>
/// <item><b>Amounts:</b> one Position per tax rate, from the tax summary of the document, else from its
/// lines, else from its totals. Netto + Umsatzsteuer = Brutto to the cent; where the document does not
/// add up, its Umsatzsteuer and Brutto stay authoritative, Netto follows and a hint says so.</item>
/// <item><b>Steuerschlüssel</b> is chosen by the Fachkern from the amounts (<see cref="SteuerschluesselWahl"/>),
/// for a position without Umsatzsteuer from the hint on Übergang der Steuerschuld; an Ausgabe without
/// Umsatzsteuer from abroad or with Übergang der Steuerschuld stays empty, because the rule set has no
/// key for it and the treatment needs a person.</item>
/// <item><b>Anlage</b> only by a metering point number or a site named on the document, and only when that
/// leads to exactly one plant.</item>
/// </list>
/// </remarks>
public static class BelegerkennungRegeln
{
    /// <summary>The label a Vorschlag of the recognition carries in the Eingang.</summary>
    public const string Urheber = "Belegerkennung";

    public const double SicherAb = 0.9;
    public const double MittelAb = 0.7;

    /// <summary>
    /// The largest file recognition reads: below the 25 MB of an upload, because the document goes
    /// inline as Base64 (a third larger) and is held in memory while the request runs.
    /// </summary>
    public const long MaxBytes = 15L * 1024 * 1024;

    /// <summary>The kinds of file the service documents as supported, among those the Belege take (not WebP).</summary>
    public static readonly IReadOnlySet<string> UnterstuetzteDateiarten = new HashSet<string>(StringComparer.Ordinal) { "application/pdf", "image/jpeg", "image/png" };

    private static readonly NumberFormatInfo Euro = new() { NumberDecimalSeparator = ",", NumberGroupSeparator = ".", NumberGroupSizes = [3] };

    private static readonly string[] Rechtsformen = ["gmbh", "ag", "kg", "og", "eu", "e u", "gesbr", "gesmbh", "co", "mbh", "se", "ltd", "inc"];

    /// <summary>How sure a value is, from the confidence of the service; without one it is to be checked.</summary>
    public static ErkennungsSicherheit Sicherheit(double? konfidenz) =>
        konfidenz switch
        {
            null => ErkennungsSicherheit.Mittel,
            >= SicherAb => ErkennungsSicherheit.Hoch,
            >= MittelAb => ErkennungsSicherheit.Mittel,
            _ => ErkennungsSicherheit.Niedrig,
        };

    public static BelegErkennungVorbereitung Vorbereiten(ErkannterBeleg beleg, ErkennungsKontext kontext)
    {
        ArgumentNullException.ThrowIfNull(beleg);
        ArgumentNullException.ThrowIfNull(kontext);
        var work = new Arbeit(beleg, kontext);
        return work.Run();
    }

    /// <summary>A UID compared without spaces, dots and case: „ATU 1234 5678“ is „ATU12345678“.</summary>
    public static string? KompakteUid(string? uid)
    {
        if (string.IsNullOrWhiteSpace(uid))
        {
            return null;
        }

        var compact = new string([.. uid.Where(char.IsLetterOrDigit)]).ToUpperInvariant();
        return compact.Length == 0 ? null : compact;
    }

    /// <summary>
    /// A name compared without case, punctuation, umlauts and legal form: „Stromabnehmer Muster AG“
    /// and „STROMABNEHMER MUSTER A.G.“ are the same.
    /// </summary>
    public static string? NormalisierterName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var lower = name.ToLowerInvariant()
            .Replace("ä", "ae", StringComparison.Ordinal)
            .Replace("ö", "oe", StringComparison.Ordinal)
            .Replace("ü", "ue", StringComparison.Ordinal)
            .Replace("ß", "ss", StringComparison.Ordinal)
            .Replace("&", " ", StringComparison.Ordinal);
        var builder = new StringBuilder();
        foreach (var character in lower)
        {
            builder.Append(char.IsLetterOrDigit(character) ? character : ' ');
        }

        var words = builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

        // Legal forms written apart („e. U.“, „Ges. m. b. H.“) are joined before they are dropped.
        var joined = string.Join(' ', words);
        foreach (var form in new[] { "ges m b h", "g m b h", "e u", "a g", "k g", "o g" })
        {
            joined = (" " + joined + " ").Replace(" " + form + " ", " " + form.Replace(" ", string.Empty, StringComparison.Ordinal) + " ", StringComparison.Ordinal).Trim();
        }

        var kept = joined.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(word => !Rechtsformen.Contains(word)).ToList();
        return kept.Count == 0 ? null : string.Join(' ', kept);
    }

    /// <summary>An amount as people read it: „1.234,56 €“.</summary>
    public static string Betrag(decimal betrag) => betrag.ToString("#,##0.00", Euro) + " €";

    private static string Datum(DateOnly datum) => datum.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    private static string Prozent(decimal satz) => satz.ToString("0.##", Euro) + " %";

    private static double? Schwaecher(params double?[] konfidenzen)
    {
        var known = konfidenzen.Where(konfidenz => konfidenz is not null).Select(konfidenz => konfidenz!.Value).ToList();
        return known.Count == 0 ? null : known.Min();
    }

    /// <summary>One run of the rules; collects fields, gaps and hints on the way.</summary>
    private sealed class Arbeit(ErkannterBeleg beleg, ErkennungsKontext kontext)
    {
        private readonly List<ErkanntesBuchungsfeld> _felder = [];
        private readonly List<NichtGefundenesFeld> _nichtGefunden = [];
        private readonly List<string> _hinweise = [];
        private readonly List<string> _fehlt = [];
        private readonly HashSet<string> _genannt = new(StringComparer.Ordinal);

        /// <summary>A credit of a supplier: the amounts are booked negative.</summary>
        private bool _negativ;

        /// <summary>What was read of a partner the Mandant does not have yet.</summary>
        private PartnerVorschlag? _neuerPartner;

        public BelegErkennungVorbereitung Run()
        {
            var (art, partnerName, partnerUid, mandantSeiteUid) = ArtUndSeite();
            Pruefe(mandantSeiteUid);
            var partner = Partner(art, partnerName, partnerUid);

            var belegnummer = Belegnummer();
            var belegdatum = Feld("belegdatum", "Belegdatum", beleg.Belegdatum, Datum, required: true);
            var leistung = beleg.LeistungBis ?? beleg.LeistungVon;
            DateOnly? leistungsdatum = null;
            if (leistung is not null)
            {
                leistungsdatum = leistung.Wert;
                var text = beleg.LeistungVon is { } von && beleg.LeistungBis is { } bis && von.Wert != bis.Wert
                    ? $"{Datum(von.Wert)} bis {Datum(bis.Wert)}"
                    : Datum(leistung.Wert);
                Merke("leistungsdatum", "Leistungsdatum", text, Schwaecher(beleg.LeistungVon?.Konfidenz, beleg.LeistungBis?.Konfidenz), leistung.Stelle);
            }
            else
            {
                _nichtGefunden.Add(new NichtGefundenesFeld("leistungsdatum", "Leistungsdatum oder -zeitraum", null));
            }

            // Payment is never read, only assumed, and marked so: cash on the day only for a recognised till
            // receipt, otherwise the bank without a date (paid is what the bank says). A photo alone says nothing.
            var bar = beleg.Belegart?.Wert == ErkannteBelegart.Kassenbon;
            var zahlungsweg = bar ? Zahlungsweg.Bar : Zahlungsweg.Bank;
            DateOnly? zahlungsdatum = bar ? belegdatum : null;
            Merke("zahlungsweg", "Zahlungsweg", bar ? "Bar (angenommen: Kassenbon)" : "Bank (angenommen)", null, null);
            if (zahlungsdatum is { } bezahlt)
            {
                // Under Istbesteuerung this day decides the period: it has to be looked at.
                Merke("zahlungsdatum", "Zahlungsdatum", $"{Datum(bezahlt)} (angenommen: am Belegdatum bezahlt)", null, null);
            }

            if (beleg.AnzahlDokumente is > 1)
            {
                _hinweise.Add($"Die Datei enthält vermutlich mehrere Dokumente ({beleg.AnzahlDokumente}); gelesen wurde nur das erste. Bitte jedes Dokument als eigenen Beleg ablegen.");
            }

            if (beleg.SeitenDerDatei is { } seitenDerDatei && beleg.Seiten is { } gelesen && seitenDerDatei > gelesen)
            {
                _hinweise.Add($"Die Datei hat {seitenDerDatei} Seiten, gelesen wurden {gelesen}. Stehen Angaben auf den übrigen Seiten, bitte von dort übernehmen.");
            }

            if (beleg.Waehrung is { } waehrung && !string.Equals(waehrung.Wert.Trim(), "EUR", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(waehrung.Wert))
            {
                _hinweise.Add($"Der Beleg lautet auf {waehrung.Wert.Trim()}. Gebucht wird in Euro: bitte die Beträge laut Kontoauszug eintragen.");
                _fehlt.Add("Beträge in Euro");
            }

            var kategorie = Kategorie(art, partner);
            var regelwerk = Regelwerk(belegdatum ?? leistungsdatum);
            var positionen = Positionen(art, partner, kategorie, regelwerk);
            var anlage = Anlage();
            Informativ();
            Sicherheiten();

            var buchung = new BuchungData(art, partner?.Id, belegnummer, belegdatum, leistungsdatum, zahlungsdatum, zahlungsweg, anlage, null, positionen);
            return new BelegErkennungVorbereitung(buchung, [.. _felder], [.. _nichtGefunden], [.. _hinweise.Distinct()], [.. _fehlt.Distinct()], _neuerPartner);
        }

        // --- Art, partner, Mandant ------------------------------------------------------------------

        private (BuchungArt Art, Erkannt<string>? Name, Erkannt<string>? Uid, Erkannt<string>? MandantSeiteUid) ArtUndSeite()
        {
            var mandantUid = KompakteUid(kontext.MandantUid);
            var mandantName = NormalisierterName(kontext.MandantName);
            var mandantIstAussteller =
                (mandantUid is not null && KompakteUid(beleg.AusstellerUid?.Wert) == mandantUid)
                || (mandantName is not null && NormalisierterName(beleg.AusstellerName?.Wert) == mandantName);

            BuchungArt art;
            string text;
            Erkannt<string>? name, uid, mandantSeite;
            ErkennungsSicherheit? hoechstens = null;
            var belegart = beleg.Belegart?.Wert;
            if (belegart == ErkannteBelegart.Sonstiges)
            {
                // A reminder, a delivery note, an offer or a bank statement proves no Buchung of its own.
                (art, text, name, uid, mandantSeite) = (BuchungArt.Ausgabe, "Kein Beleg für eine Buchung?", beleg.AusstellerName, beleg.AusstellerUid, beleg.EmpfaengerUid);
                hoechstens = ErkennungsSicherheit.Niedrig;
                _fehlt.Add("Belegart");
                _hinweise.Add("Das ist vermutlich kein Beleg für eine Buchung (etwa eine Mahnung, ein Lieferschein, ein Angebot oder ein Kontoauszug). Gebucht wird er nur, wenn eine Person ihn so erfasst; sonst „verwerfen“.");
            }
            else if (belegart == ErkannteBelegart.Lieferantengutschrift && !mandantIstAussteller)
            {
                // A credit of a supplier reduces an Ausgabe: an Ausgabe with negative amounts.
                (art, text, name, uid, mandantSeite) = (BuchungArt.Ausgabe, "Ausgabe mit Minusbetrag (Gutschrift des Lieferanten)", beleg.AusstellerName, beleg.AusstellerUid, beleg.EmpfaengerUid);
                _negativ = true;
                _hinweise.Add("Gutschrift eines Lieferanten: als Ausgabe mit Minusbeträgen vorbereitet. Bitte mit der ursprünglichen Rechnung vergleichen.");
            }
            else if (belegart == ErkannteBelegart.Gutschrift && !mandantIstAussteller)
            {
                // Self-billing (the customer issues it, an Einnahme) only when the document or the partner says so.
                var (aussteller, _) = FindePartner(beleg.AusstellerName, beleg.AusstellerUid);
                var ueblichEinnahme = aussteller?.DefaultKategorieId is { } id && kontext.Kategorien.Any(kategorie => kategorie.Id == id && kategorie.Kind == KategorieKind.Einnahme);
                (art, name, uid, mandantSeite) = (BuchungArt.Einnahme, beleg.AusstellerName, beleg.AusstellerUid, beleg.EmpfaengerUid);
                if (beleg.UebergangSteuerschuld?.Wert == true || ueblichEinnahme)
                {
                    text = "Einnahme (Gutschrift des Abnehmers)";
                }
                else
                {
                    text = "Gutschrift – Einnahme oder Ausgabe?";
                    hoechstens = ErkennungsSicherheit.Mittel;
                    _fehlt.Add("Art");
                    _hinweise.Add("Gutschrift: Ob sie ein Abnehmer ausgestellt hat (Einnahme, etwa für eingespeisten Strom) oder ein Lieferant (Ausgabe mit Minusbetrag), ist nicht sicher. Bitte die Art wählen.");
                }
            }
            else if (mandantIstAussteller)
            {
                (art, text, name, uid, mandantSeite) = (BuchungArt.Einnahme, "Einnahme (eigene Rechnung)", beleg.EmpfaengerName, beleg.EmpfaengerUid, beleg.AusstellerUid);
            }
            else
            {
                (art, text, name, uid, mandantSeite) = (BuchungArt.Ausgabe, belegart == ErkannteBelegart.Kassenbon ? "Ausgabe (Kassenbon)" : "Ausgabe", beleg.AusstellerName, beleg.AusstellerUid, beleg.EmpfaengerUid);
            }

            Merke("art", "Art", text, beleg.Belegart?.Konfidenz, beleg.Belegart?.Stelle, hoechstens);
            return (art, name, uid, mandantSeite);
        }

        /// <summary>A UID of the Mandant's side that is not the Mandant's own: maybe the document of someone else.</summary>
        private void Pruefe(Erkannt<string>? mandantSeiteUid)
        {
            var gelesen = KompakteUid(mandantSeiteUid?.Wert);
            var eigene = KompakteUid(kontext.MandantUid);
            if (gelesen is not null && eigene is not null && gelesen != eigene)
            {
                _hinweise.Add($"Der Beleg nennt für diesen Betrieb die UID-Nummer {gelesen}, hinterlegt ist {eigene}. Bitte prüfen, ob der Beleg zu diesem Mandanten gehört.");
            }
        }

        /// <summary>The one partner of the Mandant with this UID, else with this normalised name; null when none or several fit.</summary>
        private (ErkennungsPartner? Partner, Erkannt<string>? Quelle) FindePartner(Erkannt<string>? name, Erkannt<string>? uid)
        {
            var gelesenUid = KompakteUid(uid?.Wert);
            if (gelesenUid is not null)
            {
                var byUid = kontext.Partner.Where(partner => KompakteUid(partner.Uid) == gelesenUid).ToList();
                if (byUid.Count == 1)
                {
                    return (byUid[0], uid);
                }
            }

            var gelesenName = NormalisierterName(name?.Wert);
            var byName = gelesenName is null ? [] : kontext.Partner.Where(partner => NormalisierterName(partner.Name) == gelesenName).ToList();
            return byName.Count == 1 ? (byName[0], name) : (null, null);
        }

        private ErkennungsPartner? Partner(BuchungArt art, Erkannt<string>? name, Erkannt<string>? uid)
        {
            var gelesenUid = KompakteUid(uid?.Wert);
            var gelesenName = NormalisierterName(name?.Wert);
            var (found, quelle) = FindePartner(name, uid);
            var mehrereMitNamen = found is null && gelesenName is not null && kontext.Partner.Count(partner => NormalisierterName(partner.Name) == gelesenName) > 1;
            if (mehrereMitNamen)
            {
                _hinweise.Add($"Mehrere Geschäftspartner heißen wie „{name!.Wert.Trim()}“; bitte den richtigen wählen.");
            }

            if (found is not null)
            {
                // A UID read that contradicts the partner found by name is worth a look.
                if (quelle == name && gelesenUid is not null && KompakteUid(found.Uid) is { } bekannt && bekannt != gelesenUid)
                {
                    _hinweise.Add($"Der Beleg nennt die UID-Nummer {gelesenUid}, beim Geschäftspartner {found.Name} ist {bekannt} hinterlegt.");
                }

                Merke("partnerId", "Geschäftspartner", found.Name, quelle!.Konfidenz, quelle.Stelle);
                return found;
            }

            var gelesen = string.Join(", ", new[] { name?.Wert.Trim(), gelesenUid is null ? null : $"UID {gelesenUid}" }.Where(part => !string.IsNullOrEmpty(part)));
            _nichtGefunden.Add(new NichtGefundenesFeld("partnerId", "Geschäftspartner", gelesen.Length == 0 ? null : gelesen));
            _fehlt.Add("Geschäftspartner");
            if (gelesen.Length > 0)
            {
                _hinweise.Add($"Kein Geschäftspartner passt zu „{gelesen}“. Bitte einen wählen oder ihn beim Feld „Geschäftspartner“ neu anlegen; von selbst wird keiner angelegt.");
            }

            // Several fit: one of them is to be chosen, not another one created.
            if (!mehrereMitNamen && !(gelesenUid is not null && kontext.Partner.Any(partner => KompakteUid(partner.Uid) == gelesenUid)))
            {
                // Address and IBAN are read of the issuer only. The IBAN is that of the partner only where the Mandant pays:
                // on a credit it is the Mandant's own.
                var vomAussteller = ReferenceEquals(name, beleg.AusstellerName);
                _neuerPartner = PartnerVorschlagRegeln.Aus(
                    name?.Wert,
                    uid?.Wert,
                    vomAussteller ? beleg.AusstellerAnschrift?.Wert : null,
                    vomAussteller && art == BuchungArt.Ausgabe && !_negativ ? beleg.Iban?.Wert : null);
            }

            return null;
        }

        // --- Header fields ----------------------------------------------------------------------------

        private string? Belegnummer()
        {
            var gelesen = beleg.Belegnummer?.Wert.Trim();
            if (string.IsNullOrEmpty(gelesen))
            {
                _nichtGefunden.Add(new NichtGefundenesFeld("belegnummer", "Belegnummer", null));
                _fehlt.Add("Belegnummer");
                return null;
            }

            if (gelesen.Length > Limits.Number)
            {
                _nichtGefunden.Add(new NichtGefundenesFeld("belegnummer", "Belegnummer", gelesen[..Limits.Number] + "…"));
                _hinweise.Add($"Die erkannte Belegnummer ist länger als {Limits.Number} Zeichen; bitte die richtige eintragen.");
                _fehlt.Add("Belegnummer");
                return null;
            }

            Merke("belegnummer", "Belegnummer", gelesen, beleg.Belegnummer!.Konfidenz, beleg.Belegnummer.Stelle);
            return gelesen;
        }

        private DateOnly? Feld(string feld, string label, Erkannt<DateOnly>? wert, Func<DateOnly, string> text, bool required)
        {
            if (wert is null)
            {
                _nichtGefunden.Add(new NichtGefundenesFeld(feld, label, null));
                if (required)
                {
                    _fehlt.Add(label);
                }

                return null;
            }

            Merke(feld, label, text(wert.Wert), wert.Konfidenz, wert.Stelle);
            return wert.Wert;
        }

        private Guid? Kategorie(BuchungArt art, ErkennungsPartner? partner)
        {
            var kind = art == BuchungArt.Einnahme ? KategorieKind.Einnahme : KategorieKind.Ausgabe;
            var kategorie = partner?.DefaultKategorieId is { } id ? kontext.Kategorien.FirstOrDefault(entry => entry.Id == id) : null;
            if (kategorie is { Aktiv: true, NichtAnsetzbar: false } && kategorie.Kind == kind)
            {
                return kategorie.Id;
            }

            _nichtGefunden.Add(new NichtGefundenesFeld("positionen.0.kategorieId", "Kategorie", null));
            _fehlt.Add("Kategorie");
            if (partner is not null)
            {
                _hinweise.Add(kategorie is null
                    ? $"Für {partner.Name} ist keine übliche Kategorie hinterlegt; bitte eine wählen."
                    : $"Die übliche Kategorie von {partner.Name} ({kategorie.Name}) passt nicht zu einer {(kind == KategorieKind.Einnahme ? "Einnahme" : "Ausgabe")}; bitte eine wählen.");
            }

            return null;
        }

        private Jahresregelwerk? Regelwerk(DateOnly? tag)
        {
            if (tag is null)
            {
                return null;
            }

            if (!Regelwerke.Exists(tag.Value.Year))
            {
                _hinweise.Add($"Für {tag.Value.Year} gibt es noch kein Regelwerk mit Steuerschlüsseln.");
                return null;
            }

            return Regelwerke.ForJahr(tag.Value.Year);
        }

        // --- Amounts and keys ------------------------------------------------------------------------

        /// <summary>One Position to be: a tax rate with its amounts as read and the lines behind it.</summary>
        private sealed record Gruppe(
            decimal? Satz,
            Erkannt<decimal>? Netto,
            Erkannt<decimal>? Umsatzsteuer,
            Erkannt<decimal>? Brutto,
            IReadOnlyList<string> Texte,
            double? SatzKonfidenz);

        private List<BuchungPositionData> Positionen(BuchungArt art, ErkennungsPartner? partner, Guid? kategorieId, Jahresregelwerk? regelwerk)
        {
            var gruppen = Gruppen();
            if (gruppen.Count == 0)
            {
                _nichtGefunden.Add(new NichtGefundenesFeld("positionen.0.brutto", "Beträge", null));
                _fehlt.Add("Beträge");
                return [new BuchungPositionData(null, kategorieId, null, null, null, null, null)];
            }

            var kind = art == BuchungArt.Einnahme ? KategorieKind.Einnahme : KategorieKind.Ausgabe;
            var result = new List<BuchungPositionData>();
            for (var index = 0; index < gruppen.Count; index++)
            {
                var gruppe = gruppen[index];
                var prefix = $"positionen.{index}";
                var (netto, umsatzsteuer, brutto) = Betraege(gruppe, prefix, regelwerk, kind);
                if (_negativ)
                {
                    // Printed as positive amounts, booked as a reduction.
                    (netto, umsatzsteuer, brutto) = (Negativ(netto), Negativ(umsatzsteuer), Negativ(brutto));
                }

                var schluessel = netto is null || umsatzsteuer is null ? null : Schluessel(gruppe, prefix, netto.Value, umsatzsteuer.Value, kind, regelwerk, partner);
                var bezeichnung = Bezeichnung(gruppe, gruppen.Count);
                if (bezeichnung is not null)
                {
                    Merke($"{prefix}.bezeichnung", "Bezeichnung", bezeichnung, Schwaecher([.. beleg.Positionen.Select(position => position.Bezeichnung?.Konfidenz)]), null);
                }

                result.Add(new BuchungPositionData(bezeichnung, kategorieId, schluessel, netto, umsatzsteuer, brutto, null));
            }

            // The positions against the total of the document, if it names one.
            if (beleg.SummeBrutto is { } summe && result.All(position => position.Brutto is not null))
            {
                var gesamt = result.Sum(position => position.Brutto!.Value);
                var laut = MoneyRounding.ToCents(summe.Wert);
                if (_negativ)
                {
                    laut = -Math.Abs(laut);
                }

                if (gesamt != laut)
                {
                    // Something was read wrong or left out: no Vorschlag; the form here says what does not add up.
                    _fehlt.Add("Beträge");
                    _hinweise.Add($"Die Positionen ergeben {Betrag(gesamt)}, der Beleg nennt als Gesamtbetrag {Betrag(laut)}. Bitte die Beträge mit dem Original vergleichen.");
                }
            }

            return result;
        }

        private static decimal? Negativ(decimal? betrag) => betrag is { } wert ? -Math.Abs(wert) : null;

        private List<Gruppe> Gruppen()
        {
            // The tax summary of the document is what the UVA needs: one Position per rate.
            var steuerzeilen = beleg.Steuerzeilen.Where(zeile => zeile.Netto is not null || zeile.Umsatzsteuer is not null).ToList();
            var zeilen = beleg.Positionen.Where(zeile => zeile.Netto is not null || zeile.Brutto is not null).ToList();
            var alleTexte = beleg.Positionen.Select(zeile => zeile.Bezeichnung?.Wert.Trim()).OfType<string>().Where(text => text.Length > 0).ToList();

            if (steuerzeilen.Count > 1 || (steuerzeilen.Count == 1 && beleg.SummeBrutto is null && beleg.SummeNetto is null))
            {
                return
                [
                    .. steuerzeilen.Select(zeile => new Gruppe(
                        zeile.SteuersatzProzent?.Wert,
                        zeile.Netto,
                        zeile.Umsatzsteuer,
                        null,
                        steuerzeilen.Count == 1
                            ? alleTexte
                            : [.. beleg.Positionen.Where(position => position.SteuersatzProzent?.Wert == zeile.SteuersatzProzent?.Wert).Select(position => position.Bezeichnung?.Wert.Trim()).OfType<string>()],
                        zeile.SteuersatzProzent?.Konfidenz)),
                ];
            }

            var saetze = zeilen.Select(zeile => zeile.SteuersatzProzent?.Wert).Distinct().ToList();
            if (zeilen.Count > 0 && saetze.Count > 1 && saetze.All(satz => satz is not null))
            {
                // Several rates without a summary: the lines of each rate added up.
                return
                [
                    .. zeilen.GroupBy(zeile => zeile.SteuersatzProzent!.Wert).Select(gruppe => new Gruppe(
                        gruppe.Key,
                        Summe(gruppe.Select(zeile => zeile.Netto)),
                        Summe(gruppe.Select(zeile => zeile.Umsatzsteuer)),
                        Summe(gruppe.Select(zeile => zeile.Brutto)),
                        [.. gruppe.Select(zeile => zeile.Bezeichnung?.Wert.Trim()).OfType<string>()],
                        Schwaecher([.. gruppe.Select(zeile => zeile.SteuersatzProzent!.Konfidenz)]))),
                ];
            }

            // One rate: the totals of the document, else the lines added up.
            var satz = steuerzeilen.FirstOrDefault()?.SteuersatzProzent ?? zeilen.Select(zeile => zeile.SteuersatzProzent).FirstOrDefault(entry => entry is not null);
            var netto = beleg.SummeNetto ?? steuerzeilen.FirstOrDefault()?.Netto ?? Summe(zeilen.Select(zeile => zeile.Netto));
            var steuer = beleg.SummeUmsatzsteuer ?? steuerzeilen.FirstOrDefault()?.Umsatzsteuer ?? Summe(zeilen.Select(zeile => zeile.Umsatzsteuer));
            var brutto = beleg.SummeBrutto ?? Summe(zeilen.Select(zeile => zeile.Brutto));
            if (netto is null && steuer is null && brutto is null)
            {
                return [];
            }

            return [new Gruppe(satz?.Wert, netto, steuer, brutto, alleTexte, satz?.Konfidenz)];
        }

        /// <summary>The sum of amounts when every one of them is known; the weakest confidence goes with it.</summary>
        private static Erkannt<decimal>? Summe(IEnumerable<Erkannt<decimal>?> werte)
        {
            var list = werte.ToList();
            if (list.Count == 0 || list.Any(wert => wert is null))
            {
                return null;
            }

            return new Erkannt<decimal>(list.Sum(wert => MoneyRounding.ToCents(wert!.Wert)), Schwaecher([.. list.Select(wert => wert!.Konfidenz)]), list.Count == 1 ? list[0]!.Stelle : null);
        }

        private (decimal? Netto, decimal? Umsatzsteuer, decimal? Brutto) Betraege(Gruppe gruppe, string prefix, Jahresregelwerk? regelwerk, KategorieKind kind)
        {
            decimal? n = gruppe.Netto is null ? null : MoneyRounding.ToCents(gruppe.Netto.Wert);
            decimal? u = gruppe.Umsatzsteuer is null ? null : MoneyRounding.ToCents(gruppe.Umsatzsteuer.Wert);
            decimal? b = gruppe.Brutto is null ? null : MoneyRounding.ToCents(gruppe.Brutto.Wert);
            if (gruppe.Netto is not null)
            {
                Merke($"{prefix}.netto", "Netto", Betrag(n!.Value), gruppe.Netto.Konfidenz, gruppe.Netto.Stelle);
            }

            if (gruppe.Umsatzsteuer is not null)
            {
                Merke($"{prefix}.ust", "Umsatzsteuer", Betrag(u!.Value), gruppe.Umsatzsteuer.Konfidenz, gruppe.Umsatzsteuer.Stelle);
            }

            if (gruppe.Brutto is not null)
            {
                Merke($"{prefix}.brutto", "Brutto", Betrag(b!.Value), gruppe.Brutto.Konfidenz, gruppe.Brutto.Stelle);
            }

            if (u is null)
            {
                if (n is not null && b is not null)
                {
                    u = b - n;
                }
                else if (beleg.UebergangSteuerschuld?.Wert == true || gruppe.Satz == 0)
                {
                    // No tax on the document, and it says why: the amount is the net amount.
                    u = 0;
                }
                else if (n is not null && gruppe.Satz is { } satz && regelwerk is not null
                         && SteuerschluesselWahl.Waehlbar(regelwerk, kind).FirstOrDefault(key => key.RatePercent == satz) is { } key)
                {
                    u = key.CalculateUmsatzsteuer(n.Value);
                    _hinweise.Add($"Die Umsatzsteuer steht nicht auf dem Beleg; {Betrag(u.Value)} sind aus {Prozent(satz)} gerechnet. Bitte mit dem Original vergleichen.");
                }
                else
                {
                    _nichtGefunden.Add(new NichtGefundenesFeld($"{prefix}.ust", "Umsatzsteuer", null));
                    _fehlt.Add("Umsatzsteuer");
                    return (n, null, b);
                }
            }

            if (n is null && b is null)
            {
                _nichtGefunden.Add(new NichtGefundenesFeld($"{prefix}.brutto", "Betrag", null));
                _fehlt.Add("Beträge");
                return (null, u, null);
            }

            var steuer = u.Value;
            var netto = n ?? (b!.Value - steuer);
            if (b is not { } brutto)
            {
                return (netto, steuer, netto + steuer);
            }

            if (netto + steuer != brutto)
            {
                // The document does not add up: its tax and its total count, the net amount follows.
                _hinweise.Add($"Die Beträge auf dem Beleg passen nicht zusammen: netto {Betrag(netto)} und Umsatzsteuer {Betrag(steuer)} ergeben {Betrag(netto + steuer)}, der Beleg nennt brutto {Betrag(brutto)}. Übernommen sind Umsatzsteuer und Bruttobetrag laut Beleg; netto ist daraus gerechnet ({Betrag(brutto - steuer)}).");
                netto = brutto - steuer;
                _felder.RemoveAll(feld => feld.Feld == $"{prefix}.netto");
            }

            return (netto, steuer, brutto);
        }

        private string? Schluessel(Gruppe gruppe, string prefix, decimal netto, decimal umsatzsteuer, KategorieKind kind, Jahresregelwerk? regelwerk, ErkennungsPartner? partner)
        {
            if (regelwerk is null)
            {
                _nichtGefunden.Add(new NichtGefundenesFeld($"{prefix}.steuerschluessel", "Steuerschlüssel", null));
                _fehlt.Add("Steuerschlüssel");
                return null;
            }

            Steuerschluessel? key = null;
            if (umsatzsteuer != 0)
            {
                var treffer = SteuerschluesselWahl.NachBetraegen(regelwerk, kind, netto, umsatzsteuer, gruppe.Satz);
                key = treffer.Befunde.Contains(SteuerschluesselBefund.PasstZuKeinemSatz) ? null : treffer.Schluessel;
                foreach (var befund in treffer.Befunde)
                {
                    _hinweise.Add(befund switch
                    {
                        SteuerschluesselBefund.PasstZuKeinemSatz => $"Umsatzsteuer {Betrag(umsatzsteuer)} auf netto {Betrag(netto)} passt zu keinem Steuersatz des Jahres {regelwerk.Jahr}; bitte den Steuerschlüssel wählen.",
                        SteuerschluesselBefund.SatzWeichtAb => $"Der Beleg nennt {Prozent(gruppe.Satz ?? 0)}, die Beträge passen zu {Prozent(treffer.Schluessel!.RatePercent)}. Bitte prüfen.",
                        _ => $"Die Umsatzsteuer laut Beleg ({Betrag(umsatzsteuer)}) weicht um einen Cent von der gerechneten ({Betrag(treffer.GerechneteUmsatzsteuer ?? 0)}) ab; es zählt der Betrag laut Beleg.",
                    });
                }
            }
            ErkennungsSicherheit? hoechstens = null;
            var ausUeblichem = false;
            if (umsatzsteuer == 0)
            {
                (key, hoechstens, ausUeblichem) = OhneUmsatzsteuer(kind, regelwerk, partner);
            }

            if (key is null)
            {
                _nichtGefunden.Add(new NichtGefundenesFeld($"{prefix}.steuerschluessel", "Steuerschlüssel", null));
                _fehlt.Add("Steuerschlüssel");
                return null;
            }

            var konfidenz = umsatzsteuer == 0 ? beleg.UebergangSteuerschuld?.Konfidenz ?? gruppe.SatzKonfidenz : Schwaecher(gruppe.Umsatzsteuer?.Konfidenz, gruppe.Netto?.Konfidenz ?? gruppe.Brutto?.Konfidenz);
            Merke($"{prefix}.steuerschluessel", "Steuerschlüssel", key.Label, konfidenz, umsatzsteuer == 0 ? beleg.UebergangSteuerschuld?.Stelle : gruppe.Umsatzsteuer?.Stelle, hoechstens);
            if (!ausUeblichem && partner?.DefaultSteuerschluessel is { Length: > 0 } ueblich && ueblich != key.Code)
            {
                _hinweise.Add($"Nach den Beträgen passt „{key.Label}“; bei {partner.Name} ist sonst {ueblich} üblich. Bitte prüfen.");
            }

            return key.Code;
        }

        /// <summary>
        /// The key for a position without Umsatzsteuer, where the document or the partner says enough to
        /// choose one: the Übergang der Steuerschuld for an Einnahme, the partner's usual zero-tax key of
        /// the year, or for a domestic Ausgabe the key without Vorsteuer. A key taken from the partner and
        /// not from the document counts as „to be checked“. Where the document and the usual key disagree,
        /// or the supplier is abroad, it stays empty with a sentence why.
        /// </summary>
        private (Steuerschluessel? Key, ErkennungsSicherheit? Hoechstens, bool AusUeblichem) OhneUmsatzsteuer(KategorieKind kind, Jahresregelwerk regelwerk, ErkennungsPartner? partner)
        {
            var uebergang = beleg.UebergangSteuerschuld?.Wert == true;
            Steuerschluessel? ueblich = null;
            if (partner?.DefaultSteuerschluessel is { Length: > 0 } code && regelwerk.TryGetSteuerschluessel(code, out var found) && found.Kind == kind && found.NurFuerZeile is null)
            {
                ueblich = found;
            }

            if (kind == KategorieKind.Einnahme)
            {
                if (uebergang && regelwerk.TryGetSteuerschluessel("RC", out var rc))
                {
                    return (rc, null, false);
                }

                if (ueblich is { RatePercent: 0 })
                {
                    _hinweise.Add($"Keine Umsatzsteuer auf dem Beleg; übernommen ist der bei {partner!.Name} übliche Schlüssel „{ueblich.Label}“. Bitte prüfen.");
                    return (ueblich, ErkennungsSicherheit.Mittel, true);
                }

                _hinweise.Add(ueblich is null
                    ? "Auf dem Beleg steht keine Umsatzsteuer und kein Hinweis auf den Übergang der Steuerschuld; bitte den Steuerschlüssel wählen."
                    : $"Auf dem Beleg steht keine Umsatzsteuer, bei {partner!.Name} ist sonst „{ueblich.Label}“ üblich. Bitte den Steuerschlüssel wählen.");
                return (null, null, false);
            }

            if (uebergang)
            {
                _hinweise.Add($"Der Beleg sagt, dass die Steuerschuld auf den Empfänger übergeht. Für eine solche Ausgabe hat das Regelwerk {regelwerk.Jahr} keinen Steuerschlüssel; bitte mit der Steuerberatung klären, wie sie zu buchen ist.");
                return (null, null, false);
            }

            var lieferantUid = KompakteUid(beleg.AusstellerUid?.Wert);
            if (lieferantUid is not null && !lieferantUid.StartsWith("AT", StringComparison.Ordinal))
            {
                if (!IstEuUid(lieferantUid))
                {
                    _hinweise.Add($"Rechnung aus einem Land außerhalb der EU ({lieferantUid}) ohne Umsatzsteuer: Ob Einfuhrumsatzsteuer oder der Übergang der Steuerschuld gilt, bitte mit der Steuerberatung klären und den Steuerschlüssel selbst wählen.");
                    return (null, null, false);
                }

                if (ueblich is { IsInnergemeinschaftlicherErwerb: true })
                {
                    _hinweise.Add($"Rechnung aus einem anderen EU-Land ({lieferantUid}) ohne Umsatzsteuer: als „{ueblich.Label}“ vorbereitet, wie bei {partner!.Name} üblich. Bitte prüfen.");
                    return (ueblich, ErkennungsSicherheit.Mittel, true);
                }

                _hinweise.Add($"Rechnung aus einem anderen EU-Land ({lieferantUid}) ohne Umsatzsteuer: vermutlich Innergemeinschaftlicher Erwerb 20 % (Erwerbsteuer und Vorsteuer in der UVA). Bitte den Steuerschlüssel wählen.");
                return (null, null, false);
            }

            if (ueblich is not null)
            {
                if (ueblich.RatePercent == 0)
                {
                    // The partner's usual zero-tax key fits a document without tax.
                    return (ueblich, ueblich.IsInnergemeinschaftlicherErwerb ? ErkennungsSicherheit.Mittel : null, true);
                }

                _hinweise.Add($"Auf dem Beleg steht keine Umsatzsteuer, bei {partner!.Name} ist sonst „{ueblich.Label}“ üblich. Bitte den Steuerschlüssel wählen.");
                return (null, null, false);
            }

            return (SteuerschluesselWahl.Waehlbar(regelwerk, kind).FirstOrDefault(key => key.RatePercent == 0 && !key.AllowsVorsteuerabzug), null, false);
        }

        private static readonly string[] EuLaender =
            ["BE", "BG", "CY", "CZ", "DE", "DK", "EE", "EL", "ES", "FI", "FR", "HR", "HU", "IE", "IT", "LT", "LU", "LV", "MT", "NL", "PL", "PT", "RO", "SE", "SI", "SK", "XI"];

        /// <summary>A UID of another member state (by its prefix; Northern Ireland as XI).</summary>
        private static bool IstEuUid(string uid) => uid.Length > 2 && EuLaender.Contains(uid[..2], StringComparer.Ordinal);

        private static string? Bezeichnung(Gruppe gruppe, int anzahl)
        {
            var texte = gruppe.Texte.Where(text => text.Length > 0).Distinct().ToList();
            var text = texte.Count switch
            {
                0 => anzahl > 1 && gruppe.Satz is { } satz ? $"Positionen mit {Prozent(satz)}" : null,
                1 => texte[0],
                _ => string.Join(", ", texte),
            };
            return text is { Length: > Limits.Text } ? text[..(Limits.Text - 1)] + "…" : text;
        }

        // --- Plant ------------------------------------------------------------------------------------

        private Guid? Anlage()
        {
            if (kontext.Anlagen.Count == 0)
            {
                return null;
            }

            if (KompakteUid(beleg.Zaehlpunkt?.Wert) is { } zaehlpunkt)
            {
                var byZaehlpunkt = kontext.Anlagen.Where(anlage => anlage.Zaehlpunkte.Any(nummer => KompakteUid(nummer) == zaehlpunkt)).ToList();
                if (byZaehlpunkt.Count == 1)
                {
                    Merke("anlageId", "Anlage", byZaehlpunkt[0].Name, beleg.Zaehlpunkt!.Konfidenz, beleg.Zaehlpunkt.Stelle);
                    return byZaehlpunkt[0].Id;
                }
            }

            // A site named on the document: in the site address or in the text of the lines.
            var texte = new[] { beleg.Leistungsort?.Wert }
                .Concat(beleg.Positionen.Select(position => position.Bezeichnung?.Wert))
                .OfType<string>()
                .Select(text => " " + NormalisierterName(text) + " ")
                .ToList();
            var standorte = kontext.Anlagen
                .GroupBy(anlage => anlage.StandortId)
                .Where(standort =>
                {
                    var name = NormalisierterName(standort.First().StandortName);
                    var strasse = NormalisierterName(standort.First().StandortStrasse);
                    return texte.Any(text => (name is not null && text.Contains($" {name} ", StringComparison.Ordinal))
                                             || (strasse is not null && text.Contains($" {strasse} ", StringComparison.Ordinal)));
                })
                .ToList();
            if (standorte.Count == 1 && standorte[0].Count() == 1)
            {
                var anlage = standorte[0].Single();
                Merke("anlageId", "Anlage", anlage.Name, Schwaecher(beleg.Leistungsort?.Konfidenz), beleg.Leistungsort?.Stelle);
                return anlage.Id;
            }

            _nichtGefunden.Add(new NichtGefundenesFeld("anlageId", "Anlage", beleg.Zaehlpunkt?.Wert ?? beleg.Leistungsort?.Wert));
            return null;
        }

        /// <summary>Payment details: shown beside the result, not part of the Buchung.</summary>
        private void Informativ()
        {
            if (beleg.Iban is { } iban)
            {
                Merke("iban", "IBAN", iban.Wert.Trim(), iban.Konfidenz, iban.Stelle);
            }

            if (beleg.Zahlungsreferenz is { } referenz)
            {
                Merke("zahlungsreferenz", "Zahlungsreferenz", referenz.Wert.Trim(), referenz.Konfidenz, referenz.Stelle);
            }
        }

        /// <summary>
        /// Keeps a read field. <paramref name="hoechstens"/> caps how sure it counts when the value is not
        /// what was read but what the rules made of it (an assumed key, an art that is in doubt); such a
        /// field is explained by its own hint and not named again by <see cref="Sicherheiten"/>.
        /// </summary>
        private void Merke(string feld, string label, string? text, double? konfidenz, ErkannteStelle? stelle, ErkennungsSicherheit? hoechstens = null)
        {
            var sicherheit = Sicherheit(konfidenz);
            if (hoechstens is { } cap && (int)cap > (int)sicherheit)
            {
                sicherheit = cap;
            }

            if (hoechstens is not null)
            {
                _genannt.Add(feld);
            }

            _felder.RemoveAll(entry => entry.Feld == feld);
            _felder.Add(new ErkanntesBuchungsfeld(feld, label, text, sicherheit, konfidenz, stelle));
        }

        /// <summary>
        /// What the confidence of the fields that feed the Buchung means for the Vorschlag: a field read
        /// with low confidence holds it back (the values stay for the form here, the field marked); a field
        /// to be checked – read with medium confidence, delivered without one, or assumed – is named in a
        /// hint, so the Vorschlag needs a look in the Eingang and is never confirmed in bulk. A missing
        /// confidence is no reason to hold anything back: the service may simply not deliver one.
        /// </summary>
        private void Sicherheiten()
        {
            var tragend = _felder
                .Where(feld => feld.Feld is not ("iban" or "zahlungsreferenz" or "zahlungsweg")
                               && !feld.Feld.EndsWith(".bezeichnung", StringComparison.Ordinal)
                               && !_genannt.Contains(feld.Feld))
                .ToList();
            var unsicher = tragend.Where(feld => feld.Sicherheit == ErkennungsSicherheit.Niedrig).Select(feld => feld.Label).Distinct().ToList();
            var pruefen = tragend.Where(feld => feld.Sicherheit == ErkennungsSicherheit.Mittel).Select(feld => feld.Label).Distinct().ToList();
            if (unsicher.Count > 0)
            {
                _fehlt.Add($"sicher erkannte Angaben ({string.Join(", ", unsicher)})");
                _hinweise.Add($"Unsicher erkannt: {string.Join(", ", unsicher)}. Bitte mit dem Original vergleichen und hier buchen.");
            }

            if (pruefen.Count > 0)
            {
                _hinweise.Add($"Bitte mit dem Original vergleichen: {string.Join(", ", pruefen)}.");
            }
        }
    }
}
