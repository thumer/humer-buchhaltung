using System.Globalization;
using System.Text.Json;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Domain.Money;

namespace HumerBuchhaltung.Infrastructure.Belege.Erkennung;

/// <summary>
/// Reads the result of an analysis by Azure AI Content Understanding (API 2025-11-01) into the neutral
/// <see cref="ErkannterBeleg"/>. Understands the fields of the application's own analyzer
/// (<c>humerBeleg.analyzer.json</c>) and, as a fallback, those of <c>prebuilt-invoice</c>. Reads only:
/// a missing or malformed value stays missing, numbers are rounded to cents.
/// </summary>
/// <remarks>
/// A field looks like <c>{"type":"number","valueNumber":96.8,"confidence":0.97,"source":"D(1,4.1,6.2,…)"}</c>;
/// <c>source</c> names the page and the polygon around the value (inch for PDF, pixel for images).
/// </remarks>
internal static class ContentUnderstandingErgebnis
{
    public static ErkannterBeleg Lesen(JsonElement antwort, string quelle)
    {
        var content = antwort.TryGetProperty("result", out var result)
                      && result.TryGetProperty("contents", out var contents)
                      && contents.ValueKind == JsonValueKind.Array
                      && contents.GetArrayLength() > 0
            ? contents[0]
            : default;
        var fields = content.ValueKind == JsonValueKind.Object && content.TryGetProperty("fields", out var found) && found.ValueKind == JsonValueKind.Object
            ? found
            : default;

        int? seiten = content.ValueKind == JsonValueKind.Object
                      && content.TryGetProperty("startPageNumber", out var start) && start.TryGetInt32(out var first)
                      && content.TryGetProperty("endPageNumber", out var end) && end.TryGetInt32(out var last)
            ? last - first + 1
            : null;

        // Several contents: the service split the file into several documents; only the first is read here.
        int? dokumente = result.ValueKind == JsonValueKind.Object && result.TryGetProperty("contents", out var alle) && alle.ValueKind == JsonValueKind.Array
            ? alle.GetArrayLength()
            : null;

        return new ErkannterBeleg
        {
            Quelle = quelle,
            Seiten = seiten,
            AnzahlDokumente = dokumente,
            Belegart = Belegart(Field(fields, "DocumentType")) ?? (Field(fields, "InvoiceId") is not null ? new Erkannt<ErkannteBelegart>(ErkannteBelegart.Rechnung) : null),
            AusstellerName = Text(Field(fields, "IssuerName", "VendorName")),
            AusstellerUid = Text(Field(fields, "IssuerTaxId", "VendorTaxId")),
            AusstellerAnschrift = Text(Field(fields, "IssuerAddress", "VendorAddress")),
            EmpfaengerName = Text(Field(fields, "RecipientName", "CustomerName")),
            EmpfaengerUid = Text(Field(fields, "RecipientTaxId", "CustomerTaxId")),
            Belegnummer = Text(Field(fields, "DocumentNumber", "InvoiceId")),
            Belegdatum = Date(Field(fields, "DocumentDate", "InvoiceDate")),
            LeistungVon = Date(Field(fields, "ServiceStartDate")),
            LeistungBis = Date(Field(fields, "ServiceEndDate")),
            Positionen = [.. Items(Field(fields, "LineItems")).Select(item => new ErkanntePosition(
                Text(Field(item, "Description")),
                Money(Field(item, "NetAmount")),
                Rate(Field(item, "TaxRate")),
                Money(Field(item, "TaxAmount")),
                Money(Field(item, "GrossAmount", "TotalAmount"))))],
            Steuerzeilen = [.. Items(Field(fields, "TaxDetails")).Select(item => new ErkannteSteuerzeile(
                Rate(Field(item, "Rate")),
                Money(Field(item, "NetAmount")),
                Money(Field(item, "TaxAmount", "Amount"))))],
            SummeNetto = Money(Field(fields, "SubtotalNet", "SubtotalAmount")),
            SummeUmsatzsteuer = Money(Field(fields, "TotalTax", "TotalTaxAmount")),
            SummeBrutto = Money(Field(fields, "TotalGross", "TotalAmount")),
            Waehrung = Text(Field(fields, "CurrencyCode")) ?? Currency(Field(fields, "TotalAmount")),
            Iban = Text(Field(fields, "PaymentIban")),
            Zahlungsreferenz = Text(Field(fields, "PaymentReference")),
            UebergangSteuerschuld = Bool(Field(fields, "ReverseCharge")),
            Zaehlpunkt = Text(Field(fields, "MeteringPointId")),
            Leistungsort = Text(Field(fields, "SiteAddress", "ServiceAddress")),
        };
    }

    /// <summary>The first of the named fields that is there, as an object.</summary>
    private static JsonElement? Field(JsonElement parent, params string[] names)
    {
        if (parent.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var name in names)
        {
            if (parent.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.Object)
            {
                return field;
            }
        }

        return null;
    }

    private static IEnumerable<JsonElement> Items(JsonElement? field)
    {
        if (field is not { } array || !array.TryGetProperty("valueArray", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var item in items.EnumerateArray())
        {
            if (item.TryGetProperty("valueObject", out var properties) && properties.ValueKind == JsonValueKind.Object)
            {
                yield return properties;
            }
        }
    }

    private static Erkannt<string>? Text(JsonElement? field)
    {
        if (field is not { } value)
        {
            return null;
        }

        string? text = null;
        if (value.TryGetProperty("valueString", out var s) && s.ValueKind == JsonValueKind.String)
        {
            text = s.GetString();
        }
        else if (value.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String)
        {
            // Address fields of prebuilt analyzers may come as objects; their content is the printed text.
            text = c.GetString();
        }

        return string.IsNullOrWhiteSpace(text) ? null : Wrap(text.Trim(), value);
    }

    private static Erkannt<DateOnly>? Date(JsonElement? field) =>
        field is { } value
        && value.TryGetProperty("valueDate", out var date)
        && date.ValueKind == JsonValueKind.String
        && DateOnly.TryParse(date.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? Wrap(parsed, value)
            : null;

    private static Erkannt<bool>? Bool(JsonElement? field) =>
        field is { } value && value.TryGetProperty("valueBoolean", out var flag) && flag.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? Wrap(flag.GetBoolean(), value)
            : null;

    /// <summary>An amount: a number, or the <c>Amount</c> of a currency object (prebuilt analyzers).</summary>
    private static Erkannt<decimal>? Money(JsonElement? field)
    {
        if (field is not { } value)
        {
            return null;
        }

        if (value.TryGetProperty("valueObject", out var currency) && Field(currency, "Amount") is { } amount)
        {
            return Money(amount);
        }

        return value.TryGetProperty("valueNumber", out var number) && number.ValueKind == JsonValueKind.Number && number.TryGetDecimal(out var parsed)
            ? Wrap(MoneyRounding.ToCents(parsed), value)
            : null;
    }

    /// <summary>A tax rate in percent: prebuilt analyzers give a fraction (0.2), the own analyzer percent (20).</summary>
    private static Erkannt<decimal>? Rate(JsonElement? field)
    {
        if (field is not { } value || !value.TryGetProperty("valueNumber", out var number) || number.ValueKind != JsonValueKind.Number || !number.TryGetDecimal(out var rate))
        {
            return null;
        }

        var percent = rate is > 0 and < 1 ? rate * 100m : rate;
        return percent is < 0 or > 100 ? null : Wrap(decimal.Round(percent, 2), value);
    }

    private static Erkannt<string>? Currency(JsonElement? field) =>
        field is { } value && value.TryGetProperty("valueObject", out var currency) ? Text(Field(currency, "CurrencyCode")) : null;

    private static Erkannt<ErkannteBelegart>? Belegart(JsonElement? field) =>
        Text(field) is { } text && Enum.TryParse<ErkannteBelegart>(text.Wert, ignoreCase: true, out var art) && Enum.IsDefined(art)
            ? new Erkannt<ErkannteBelegart>(art, text.Konfidenz, text.Stelle)
            : null;

    private static Erkannt<T> Wrap<T>(T wert, JsonElement field)
    {
        double? konfidenz = field.TryGetProperty("confidence", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetDouble() : null;
        var stelle = field.TryGetProperty("source", out var s) && s.ValueKind == JsonValueKind.String ? Stelle(s.GetString()) : null;
        return new Erkannt<T>(wert, konfidenz, stelle);
    }

    /// <summary>The first region of a source „D(page,x1,y1,…);D(…)“: its page and polygon.</summary>
    internal static ErkannteStelle? Stelle(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return null;
        }

        var first = source.Split(';', 2)[0].Trim();
        if (!first.StartsWith("D(", StringComparison.Ordinal) || !first.EndsWith(')'))
        {
            return null;
        }

        var parts = first[2..^1].Split(',');
        if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var page) || page < 1)
        {
            return null;
        }

        var polygon = new List<double>();
        foreach (var part in parts.Skip(1))
        {
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var coordinate))
            {
                return new ErkannteStelle(page);
            }

            polygon.Add(coordinate);
        }

        return new ErkannteStelle(page, polygon.Count >= 8 && polygon.Count % 2 == 0 ? polygon : null);
    }
}
