using System.Net;
using System.Text;
using System.Text.Json;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Infrastructure.Belege.Erkennung;

namespace HumerBuchhaltung.Infrastructure.Tests.Belege;

/// <summary>
/// Reading answers of Azure AI Content Understanding as the documentation of API 2025-11-01 shows
/// them, for the application's own analyzer and for prebuilt-invoice. The answers are written by hand
/// in that shape with invented values; a real answer could not be fetched for the tests.
/// </summary>
[TestClass]
public sealed class ContentUnderstandingErgebnisTests
{
    private const string OwnAnalyzer = """
        {
          "id": "00000000-0000-0000-0000-000000000001",
          "status": "Succeeded",
          "result": {
            "analyzerId": "humerBeleg",
            "apiVersion": "2025-11-01",
            "contents": [{
              "kind": "document", "unit": "inch", "startPageNumber": 1, "endPageNumber": 2,
              "fields": {
                "DocumentType": { "type": "string", "valueString": "Gutschrift", "confidence": 0.97, "source": "D(1,0.8,1.2,3.1,1.2,3.1,1.5,0.8,1.5)" },
                "IssuerName": { "type": "string", "valueString": " Stromabnehmer Muster AG ", "confidence": 0.98, "source": "D(1,0.8,0.6,3.2,0.6,3.2,0.9,0.8,0.9)" },
                "IssuerTaxId": { "type": "string", "valueString": "ATU87654321", "confidence": 0.93 },
                "DocumentNumber": { "type": "string", "valueString": "GS-2026-11-0042", "confidence": 0.96, "source": "D(1,5.1,2.0,6.9,2.0,6.9,2.2,5.1,2.2);D(2,5.1,1.0,6.9,1.0,6.9,1.2,5.1,1.2)" },
                "DocumentDate": { "type": "date", "valueDate": "2026-12-03", "confidence": 0.95 },
                "ServiceStartDate": { "type": "date", "valueDate": "2026-11-01" },
                "ServiceEndDate": { "type": "date", "valueDate": "kein Datum" },
                "LineItems": { "type": "array", "valueArray": [
                  { "type": "object", "valueObject": {
                    "Description": { "type": "string", "valueString": "Einspeisung November 2026", "confidence": 0.9 },
                    "NetAmount": { "type": "number", "valueNumber": 168.555, "confidence": 0.91 },
                    "TaxRate": { "type": "number", "valueNumber": 0 }
                  } }
                ] },
                "TaxDetails": { "type": "array", "valueArray": [] },
                "SubtotalNet": { "type": "number", "valueNumber": 168.56, "confidence": 0.94 },
                "TotalTax": { "type": "number", "valueNumber": 0, "confidence": 0.9 },
                "TotalGross": { "type": "number", "valueNumber": 168.56, "confidence": 0.96 },
                "CurrencyCode": { "type": "string", "valueString": "EUR" },
                "ReverseCharge": { "type": "boolean", "valueBoolean": true, "confidence": 0.92 },
                "MeteringPointId": { "type": "string" },
                "SiteAddress": { "type": "string", "valueString": "Musterwiese" }
              }
            }]
          },
          "usage": { "documentPagesStandard": 2 }
        }
        """;

    private const string PrebuiltInvoice = """
        {
          "status": "Succeeded",
          "result": { "contents": [{ "startPageNumber": 1, "endPageNumber": 1, "fields": {
            "VendorName": { "type": "string", "valueString": "Gasthaus Zur Musterlinde", "confidence": 0.9 },
            "InvoiceId": { "type": "string", "valueString": "2026-1124-08", "confidence": 0.88 },
            "InvoiceDate": { "type": "date", "valueDate": "2026-11-24", "confidence": 0.9 },
            "TaxDetails": { "type": "array", "valueArray": [
              { "type": "object", "valueObject": {
                "Rate": { "type": "number", "valueNumber": 0.1 },
                "NetAmount": { "type": "object", "valueObject": { "Amount": { "type": "number", "valueNumber": 38.18 }, "CurrencyCode": { "type": "string", "valueString": "EUR" } } },
                "Amount": { "type": "object", "valueObject": { "Amount": { "type": "number", "valueNumber": 3.82, "confidence": 0.8 }, "CurrencyCode": { "type": "string", "valueString": "EUR" } } }
              } }
            ] },
            "TotalAmount": { "type": "object", "valueObject": { "Amount": { "type": "number", "valueNumber": 54.3, "confidence": 0.95 }, "CurrencyCode": { "type": "string", "valueString": "EUR" } } }
          } }] }
        }
        """;

    private static ErkannterBeleg Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        return ContentUnderstandingErgebnis.Lesen(document.RootElement, "Test");
    }

    [TestMethod]
    public void Lesen_OwnAnalyzer_ReadsEveryFieldWithConfidenceAndPlace()
    {
        var beleg = Read(OwnAnalyzer);

        Assert.AreEqual(2, beleg.Seiten);
        Assert.AreEqual(ErkannteBelegart.Gutschrift, beleg.Belegart!.Wert);
        Assert.AreEqual("Stromabnehmer Muster AG", beleg.AusstellerName!.Wert, "Trimmed.");
        Assert.AreEqual(0.98, beleg.AusstellerName.Konfidenz);
        Assert.AreEqual(1, beleg.AusstellerName.Stelle!.Seite);
        Assert.HasCount(8, beleg.AusstellerName.Stelle.Polygon!);
        Assert.AreEqual(1, beleg.Belegnummer!.Stelle!.Seite, "The first region counts.");
        Assert.AreEqual(new DateOnly(2026, 12, 3), beleg.Belegdatum!.Wert);
        Assert.AreEqual(new DateOnly(2026, 11, 1), beleg.LeistungVon!.Wert);
        Assert.IsNull(beleg.LeistungVon.Konfidenz, "No confidence given, none invented.");
        Assert.IsNull(beleg.LeistungBis, "A malformed date stays missing.");
        Assert.AreEqual(168.56m, beleg.Positionen.Single().Netto!.Wert, "Rounded to cents.");
        Assert.AreEqual(0m, beleg.Positionen.Single().SteuersatzProzent!.Wert);
        Assert.IsEmpty(beleg.Steuerzeilen);
        Assert.AreEqual(0m, beleg.SummeUmsatzsteuer!.Wert);
        Assert.IsTrue(beleg.UebergangSteuerschuld!.Wert);
        Assert.IsNull(beleg.Zaehlpunkt, "A field without value is not found.");
        Assert.AreEqual("Musterwiese", beleg.Leistungsort!.Wert);
        Assert.AreEqual("EUR", beleg.Waehrung!.Wert);
    }

    [TestMethod]
    public void Lesen_PrebuiltInvoice_ReadsItsNames_CurrencyObjects_AndRatesAsFractions()
    {
        var beleg = Read(PrebuiltInvoice);

        Assert.AreEqual(ErkannteBelegart.Rechnung, beleg.Belegart!.Wert);
        Assert.AreEqual("Gasthaus Zur Musterlinde", beleg.AusstellerName!.Wert);
        Assert.AreEqual("2026-1124-08", beleg.Belegnummer!.Wert);
        var zeile = beleg.Steuerzeilen.Single();
        Assert.AreEqual(10m, zeile.SteuersatzProzent!.Wert);
        Assert.AreEqual(38.18m, zeile.Netto!.Wert);
        Assert.AreEqual(3.82m, zeile.Umsatzsteuer!.Wert);
        Assert.AreEqual(0.8, zeile.Umsatzsteuer.Konfidenz);
        Assert.AreEqual(54.30m, beleg.SummeBrutto!.Wert);
        Assert.AreEqual("EUR", beleg.Waehrung!.Wert);
    }

    [TestMethod]
    public void Lesen_SeveralContents_ReadsTheFirst_AndCountsThem()
    {
        var beleg = Read("""{ "status": "Succeeded", "result": { "contents": [ { "fields": { "DocumentNumber": { "type": "string", "valueString": "A-1" } } }, { "fields": { "DocumentNumber": { "type": "string", "valueString": "B-2" } } } ] } }""");

        Assert.AreEqual("A-1", beleg.Belegnummer!.Wert);
        Assert.AreEqual(2, beleg.AnzahlDokumente);
    }

    [TestMethod]
    public void Lesen_SupplierCreditNote_IsReadAsSuch()
    {
        var beleg = Read("""{ "status": "Succeeded", "result": { "contents": [ { "fields": { "DocumentType": { "type": "string", "valueString": "Lieferantengutschrift", "confidence": 0.9 } } } ] } }""");

        Assert.AreEqual(ErkannteBelegart.Lieferantengutschrift, beleg.Belegart!.Wert);
    }

    [TestMethod]
    public void Lesen_AnswerWithoutContents_IsAResultWithNothingFound()
    {
        var beleg = Read("""{ "status": "Succeeded", "result": { "contents": [] } }""");

        Assert.IsNull(beleg.AusstellerName);
        Assert.IsEmpty(beleg.Positionen);
        Assert.IsNull(beleg.Seiten);
    }

    [TestMethod]
    [DataRow("D(3,1,2,3,2,3,4,1,4)", 3, 8)]
    [DataRow("D(2,1.5,2.5)", 2, 0)]
    [DataRow("X(1,1,1)", 0, 0)]
    [DataRow("D(x,1,1)", 0, 0)]
    public void Stelle_ReadsPageAndPolygon(string source, int seite, int punkte)
    {
        var stelle = ContentUnderstandingErgebnis.Stelle(source);

        Assert.AreEqual(seite, stelle?.Seite ?? 0);
        Assert.AreEqual(punkte, stelle?.Polygon?.Count ?? 0);
    }

    [TestMethod]
    [DataRow(HttpStatusCode.UnsupportedMediaType, null, BelegErkennungProblem.FormatNichtUnterstuetzt)]
    [DataRow(HttpStatusCode.BadRequest, "InvalidRequest/UnsupportedContent", BelegErkennungProblem.FormatNichtUnterstuetzt)]
    [DataRow(HttpStatusCode.RequestEntityTooLarge, null, BelegErkennungProblem.ZuVieleSeiten)]
    [DataRow(HttpStatusCode.BadRequest, "InvalidRequest/PageLimitExceeded", BelegErkennungProblem.ZuVieleSeiten)]
    [DataRow(HttpStatusCode.ServiceUnavailable, null, BelegErkennungProblem.NichtErreichbar)]
    [DataRow(HttpStatusCode.TooManyRequests, null, BelegErkennungProblem.NichtErreichbar)]
    [DataRow(HttpStatusCode.Forbidden, "PermissionDenied", BelegErkennungProblem.Abgelehnt)]
    [DataRow(HttpStatusCode.NotFound, "ModelNotFound", BelegErkennungProblem.Abgelehnt)]
    public void Problem_SaysWhatThePersonCanDo(HttpStatusCode status, string? code, BelegErkennungProblem expected)
    {
        Assert.AreEqual(expected, ContentUnderstandingBelegErkennung.Problem(status, code));
    }

    [TestMethod]
    public void PdfSeiten_CountsPageObjects_NotThePageTree()
    {
        var pdf = Encoding.Latin1.GetBytes("%PDF-1.4\n1 0 obj << /Type /Pages /Kids [2 0 R 3 0 R] /Count 2 >>\n2 0 obj << /Type /Page >>\n3 0 obj <</Type/Page/Parent 1 0 R>>\n");

        Assert.AreEqual(2, PdfSeiten.Schaetzen(pdf));
    }

    [TestMethod]
    public void AnalyzerDefinition_CarriesModelsLocationAndAVersionThatFollowsTheContent()
    {
        var options = new BelegerkennungOptions { Enabled = true, Endpoint = "https://beispiel.cognitiveservices.azure.com/" };
        var definition = ContentUnderstandingBelegErkennung.AnalyzerDefinition(options);
        var again = ContentUnderstandingBelegErkennung.AnalyzerDefinition(options);
        var other = ContentUnderstandingBelegErkennung.AnalyzerDefinition(new BelegerkennungOptions { CompletionModel = "gpt-4.1-mini" });

        Assert.AreEqual("prebuilt-document", definition["baseAnalyzerId"]!.GetValue<string>());
        Assert.AreEqual("gpt-6.1-sol", definition["models"]!["completion"]!.GetValue<string>());
        Assert.AreEqual("dataZone", definition["processingLocation"]!.GetValue<string>());
        Assert.IsTrue(definition["config"]!["estimateFieldSourceAndConfidence"]!.GetValue<bool>());
        Assert.AreEqual(definition["tags"]!["humerSchema"]!.GetValue<string>(), again["tags"]!["humerSchema"]!.GetValue<string>());
        Assert.AreNotEqual(definition["tags"]!["humerSchema"]!.GetValue<string>(), other["tags"]!["humerSchema"]!.GetValue<string>());

        // Every field the parser reads is defined in the schema the application sends.
        var fields = definition["fieldSchema"]!["fields"]!.AsObject().Select(field => field.Key).ToHashSet();
        foreach (var name in new[] { "DocumentType", "IssuerName", "IssuerTaxId", "RecipientTaxId", "DocumentNumber", "DocumentDate", "ServiceStartDate", "ServiceEndDate", "LineItems", "TaxDetails", "SubtotalNet", "TotalTax", "TotalGross", "ReverseCharge", "MeteringPointId", "SiteAddress", "PaymentIban" })
        {
            Assert.Contains(name, fields);
        }
    }
}
