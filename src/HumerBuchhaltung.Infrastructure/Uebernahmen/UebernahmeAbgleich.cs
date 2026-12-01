using System.Globalization;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Uebernahmen;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Uebernahmen;

namespace HumerBuchhaltung.Infrastructure.Uebernahmen;

/// <summary>A row of the file with what it is against the rows taken over before.</summary>
/// <param name="Bestehend">The row taken over before that this one is (same key, or the same content moved).</param>
internal sealed record AbgleichZeile(
    int Quartal,
    UebernahmeDateiBuchung Buchung,
    string Ort,
    string Quelle,
    string Fingerabdruck,
    UebernahmeZeile? Bestehend,
    UebernahmeVorschlagStand? Stand,
    UebernahmeZeilenStatus Status,
    string Normalisiert,
    List<string> Hinweise)
{
    public string Key => Buchung.Key!;

    /// <summary>A changed row whose Vorschlag is still unconfirmed: on request it replaces it.</summary>
    public bool Ersetzbar => Status == UebernahmeZeilenStatus.Geaendert && Stand == UebernahmeVorschlagStand.Vorschlag;

    /// <summary>A row taken over before whose Vorschlag was rejected or Buchung deleted: on explicit wish it is handed in again.</summary>
    public bool Erneut => Bestehend is not null && Stand == UebernahmeVorschlagStand.Entfernt && Status != UebernahmeZeilenStatus.NichtUebernommen;
}

/// <summary>What the file's rows are against the rows taken over before, and which of those the file no longer has.</summary>
internal sealed record Abgleich(List<AbgleichZeile> Zeilen, List<(UebernahmeZeile Zeile, UebernahmeVorschlagStand Stand)> Fehlend);

/// <summary>
/// Recognises the rows of a transfer file again. A row is the same as one taken over before when it has the same key and
/// the same content; failing that, when a row of the same quarter taken over before has the same content (its fingerprint
/// leaves out what depends on the place in the workbook) and no row of the file claims it already: the row was moved,
/// because a row above was deleted or inserted. Only then is a row with a known key but other content „geändert“.
/// Everything else is new. Rows taken over before that nothing claims, in a quarter the file covers, are missing.
/// </summary>
internal static class UebernahmeAbgleich
{
    private static readonly CultureInfo Austrian = CultureInfo.GetCultureInfo("de-AT");

    public static Abgleich Abgleichen(
        UebernahmeDatei datei,
        IReadOnlyList<UebernahmeZeile> bestehend,
        Func<UebernahmeZeile, UebernahmeVorschlagStand> standVon,
        Func<UebernahmeDateiBuchung, string?> periodenHinweis)
    {
        var alle = datei.Quartale!
            .SelectMany(quartal => (quartal.Buchungen ?? []).Select(buchung => (Quartal: quartal.Quartal!.Value, Buchung: buchung)))
            .ToList();
        var nachKey = alle.ToDictionary(entry => entry.Buchung.Key!, StringComparer.Ordinal);
        var bestehendNachKey = bestehend.ToDictionary(zeile => zeile.Key, StringComparer.Ordinal);
        var fingerabdruecke = alle.Select(entry => UebernahmeRegeln.Fingerabdruck(entry.Buchung)).ToList();
        var zuordnung = new UebernahmeZeile?[alle.Count];
        var status = new UebernahmeZeilenStatus?[alle.Count];
        var vergeben = new HashSet<Guid>();

        // 1. Same key, same content.
        for (var index = 0; index < alle.Count; index++)
        {
            if (alle[index].Buchung.Abschnitt == UebernahmeAbschnitt.Eigenleistung)
            {
                status[index] = UebernahmeZeilenStatus.NichtUebernommen;
            }
            else if (bestehendNachKey.TryGetValue(alle[index].Buchung.Key!, out var gleich) && gleich.Fingerabdruck == fingerabdruecke[index])
            {
                Vergeben(index, gleich, UebernahmeZeilenStatus.SchonUebernommen);
            }
        }

        // 2. Same content in another row of the same quarter: moved.
        var frei = bestehend.OrderBy(zeile => Ordnung(zeile.Quelle)).ToList();
        for (var index = 0; index < alle.Count; index++)
        {
            if (status[index] is not null)
            {
                continue;
            }

            var verschoben = frei.FirstOrDefault(zeile => !vergeben.Contains(zeile.Id) && zeile.Quartal == alle[index].Quartal && zeile.Fingerabdruck == fingerabdruecke[index]);
            if (verschoben is not null)
            {
                Vergeben(index, verschoben, verschoben.Key == alle[index].Buchung.Key ? UebernahmeZeilenStatus.SchonUebernommen : UebernahmeZeilenStatus.Verschoben);
            }
        }

        // 3. A known key with other content: changed. 4. The rest is new.
        for (var index = 0; index < alle.Count; index++)
        {
            if (status[index] is not null)
            {
                continue;
            }

            if (bestehendNachKey.TryGetValue(alle[index].Buchung.Key!, out var gleich) && !vergeben.Contains(gleich.Id))
            {
                Vergeben(index, gleich, UebernahmeZeilenStatus.Geaendert);
            }
            else
            {
                status[index] = UebernahmeZeilenStatus.Neu;
            }
        }

        var zeilen = new List<AbgleichZeile>();
        for (var index = 0; index < alle.Count; index++)
        {
            var (quartal, buchung) = alle[index];
            var vorher = zuordnung[index];
            var stand = vorher is null ? (UebernahmeVorschlagStand?)null : standVon(vorher);
            var hinweise = Hinweise(buchung, nachKey);
            var zeileStatus = status[index]!.Value;
            if ((zeileStatus == UebernahmeZeilenStatus.Neu || stand == UebernahmeVorschlagStand.Entfernt) && buchung.Abschnitt != UebernahmeAbschnitt.Eigenleistung && periodenHinweis(buchung) is { } periode)
            {
                hinweise.Add(periode);
            }

            zeilen.Add(new AbgleichZeile(
                quartal,
                buchung,
                UebernahmeRegeln.Ort(quartal, buchung),
                buchung.Quelle?.ToString() ?? buchung.Key!,
                fingerabdruecke[index],
                vorher,
                stand,
                zeileStatus,
                UebernahmeRegeln.Normalisieren(buchung.Partner?.Name),
                hinweise));
        }

        var quartale = alle.Select(entry => entry.Quartal).ToHashSet();
        var fehlend = bestehend
            .Where(zeile => !vergeben.Contains(zeile.Id) && quartale.Contains(zeile.Quartal))
            .OrderBy(zeile => zeile.Quartal).ThenBy(zeile => Ordnung(zeile.Quelle))
            .Select(zeile => (zeile, standVon(zeile)))
            .ToList();
        return new Abgleich(zeilen, fehlend);

        void Vergeben(int index, UebernahmeZeile zeile, UebernahmeZeilenStatus zeilenStatus)
        {
            zuordnung[index] = zeile;
            status[index] = zeilenStatus;
            vergeben.Add(zeile.Id);
        }
    }

    /// <summary>What a person does with a row taken over that the workbook no longer has, if it is not to count.</summary>
    public static string Weg(UebernahmeVorschlagStand stand) => stand switch
    {
        UebernahmeVorschlagStand.Vorschlag => "Liegt noch im Eingang: dort ablehnen, wenn die Zeile nicht zählen soll.",
        UebernahmeVorschlagStand.Bestaetigt => "Ist schon gebucht: in den Buchungen löschen (solange der Zeitraum nicht gemeldet ist) oder stornieren, wenn sie nicht zählen soll.",
        UebernahmeVorschlagStand.Gemeldet => "Ist gebucht und gemeldet: bleibt stehen; wenn sie nicht zählen soll, im laufenden Zeitraum stornieren.",
        _ => "Ist abgelehnt oder gelöscht: zählt schon nicht, nichts zu tun.",
    };

    /// <summary>Sheet and row of „Tabelle1!7“, for ordering rows as they stand in the workbook.</summary>
    public static (string Blatt, int Zeile) Ordnung(string quelle) =>
        quelle.LastIndexOf('!') is var bang and > 0 && int.TryParse(quelle[(bang + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var zeile)
            ? (quelle[..bang], zeile)
            : (quelle, int.MaxValue);

    /// <summary>The sentences a person should read before confirming: the row's notes of level „Prüfen“ and its Storno links.</summary>
    private static List<string> Hinweise(UebernahmeDateiBuchung buchung, Dictionary<string, (int Quartal, UebernahmeDateiBuchung Buchung)> nachKey)
    {
        if (buchung.Abschnitt == UebernahmeAbschnitt.Eigenleistung)
        {
            return ["Nicht übernommen: Eigene Arbeitszeit der Beteiligten ist keine Ausgabe."];
        }

        var hinweise = (buchung.Hinweise ?? [])
            .Where(hinweis => hinweis?.Stufe == UebernahmeStufe.Pruefen && !string.IsNullOrWhiteSpace(hinweis.Text))
            .Select(hinweis => UebernahmeTexte.Kurz(hinweis!.Text!))
            .ToList();
        if (buchung.Storno is { } storno)
        {
            Add(storno.StornoVon, "Storniert den Beleg {0}.");
            Add(storno.StorniertDurch, "Wurde später mit {0} storniert.");
            Add(storno.Ersetzt, "Ersetzt den stornierten Beleg {0}.");
            Add(storno.ErsetztDurch, "Wurde storniert und durch {0} ersetzt.");
        }

        return hinweise;

        void Add(string? key, string satz)
        {
            if (key is null)
            {
                return;
            }

            var beleg = nachKey.TryGetValue(key, out var anderer)
                ? string.Create(Austrian, $"{anderer.Buchung.Belegnummer ?? anderer.Buchung.BelegnummerVorschlag} vom {anderer.Buchung.Zahlungsdatum:dd.MM.yyyy} ({UebernahmeRegeln.Ort(anderer.Quartal, anderer.Buchung)})")
                : key;
            hinweise.Add(string.Format(Austrian, satz, beleg));
        }
    }
}

/// <summary>Small text helpers of the takeover.</summary>
internal static class UebernahmeTexte
{
    private const int MaxHinweisLength = 300;

    public static string Kurz(string text)
    {
        var trimmed = text.Replace('\n', ' ').Trim();
        return trimmed.Length <= MaxHinweisLength ? trimmed : trimmed[..(MaxHinweisLength - 1)] + "…";
    }

    /// <summary>
    /// What a reported period means for a row to hand in: a row that feeds only Vorsteuer is caught up in the next open period,
    /// any other only booked there as a Nachtrag with a Berichtigung (BuchungPerioden.Einordnen). Null when its period is open.
    /// </summary>
    public static string? Periode(BuchungPerioden perioden, UebernahmeDateiBuchung buchung)
    {
        if (buchung.Art is not { } art || buchung.Belegdatum is not { } belegdatum)
        {
            return null;
        }

        var positionen = (buchung.Positionen ?? []).Select(position => new BuchungPositionData(position.Bezeichnung, null, position.Steuerschluessel, position.Netto, position.Umsatzsteuer, position.Brutto, null)).ToList();
        var stichtag = perioden.Stichtag(art, belegdatum, buchung.Leistungsdatum, buchung.Zahlungsdatum, positionen.Select(position => position.Steuerschluessel));
        var einordnung = perioden.Einordnen(stichtag, positionen);
        return einordnung.Gemeldet is null ? null
            : einordnung.NachholenIn is { } nachholen ? $"Das Quartal dieser Zeile ist schon gemeldet: Die Vorsteuer wird beim Bestätigen im {nachholen.Label} nachgeholt."
            : "Das Quartal dieser Zeile ist schon gemeldet: Diese Buchung lässt sich dort nur noch als Nachtrag mit Berichtigung buchen. Darum zuerst alle Vorschläge bestätigen und erst dann melden.";
    }
}
