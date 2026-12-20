using System.Text.Json;
using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Api.Operations;
using HumerBuchhaltung.Application.Bank;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Api.Bank;

/// <summary>A search for „Andere Buchung …“; in the body, because a name typed there must not travel in the address.</summary>
public sealed record BankSucheAnfrage(string? Suche);

/// <summary>The lines of several accounts or one, assigned in one step.</summary>
public sealed record BankZuordnenAnfrage(IReadOnlyList<BankZuordnungEingabe>? Zuordnungen);

/// <summary>
/// Bank statements of a Mandant (docs/BANKIMPORT.md): importing a statement of an account (preview, then import of exactly
/// the file previewed), the worklist of its lines with proposals, and clearing a line – assigning it to Buchungen, a
/// Vorschlag for the Eingang, a Buchung entered for it, „no business transaction“, a returned payment – and taking that back.
/// Files are checked by their content, at most 5 MB; their name is read only for the IBAN the bank puts into it.
/// </summary>
[Route(MandantRoute + "/bank")]
public sealed class BankController(IBankService bank, IOptions<JsonOptions> json) : MandantScopedController
{
    /// <summary>The form field of an import that carries its confirmation (checksum and questionable lines taken), as JSON.</summary>
    public const string BestaetigungFeld = "bestaetigung";

    [HttpGet(Name = "GetBankUebersicht")]
    [EndpointSummary("Lists the accounts of the Mandant with how many lines are open, waiting in the Eingang and cleared, and the days the statements cover.")]
    public async Task<Ok<BankUebersicht>> UebersichtAsync(CancellationToken cancellationToken) =>
        TypedResults.Ok(await bank.UebersichtAsync(cancellationToken));

    [HttpPost("konten/{kontoId:guid}/vorschau", Name = "PreviewBankauszug")]
    [StreamedUpload]
    [RequestSizeLimit(RequestLimits.BankauszugBodyBytes)]
    [EndpointSummary("Reads a statement (ELBA CSV or PDF list, up to 5 MB) and shows which lines are new, known already or questionable. Stores nothing.")]
    public async Task<Results<Ok<BankauszugVorschau>, ValidationProblem, ProblemHttpResult>> VorschauAsync(Guid kontoId, CancellationToken cancellationToken)
    {
        if (await BankUpload.ReadAsync(Request, cancellationToken) is not { } upload)
        {
            return InvalidInput.Field(BankAnswers.DateiFeld, "Bitte eine Datei wählen.");
        }

        return BankAnswers.From(await bank.VorschauAsync(kontoId, new BankDatei(upload.Inhalt, upload.Dateiname), cancellationToken));
    }

    [HttpPost("konten/{kontoId:guid}/importe", Name = "ImportBankauszug")]
    [StreamedUpload]
    [RequestSizeLimit(RequestLimits.BankauszugBodyBytes)]
    [EndpointSummary("Imports the statement of the preview (same checksum) in one transaction: new lines, and questionable ones only where named. Never twice.")]
    public async Task<Results<Ok<BankimportErgebnis>, ValidationProblem, ProblemHttpResult>> ImportierenAsync(Guid kontoId, CancellationToken cancellationToken)
    {
        if (await BankUpload.ReadAsync(Request, cancellationToken) is not { } upload)
        {
            return InvalidInput.Field(BankAnswers.DateiFeld, "Bitte eine Datei wählen.");
        }

        BankImportBestaetigung? bestaetigung = null;
        if (upload.Felder.GetValueOrDefault(BestaetigungFeld) is { } text)
        {
            try
            {
                bestaetigung = JsonSerializer.Deserialize<BankImportBestaetigung>(text, json.Value.JsonSerializerOptions);
            }
            catch (JsonException)
            {
                bestaetigung = null;
            }
        }

        if (bestaetigung is null)
        {
            return InvalidInput.Field("pruefsumme", "Bitte zuerst die Vorschau ansehen; importiert wird genau die Datei der Vorschau.");
        }

        return BankAnswers.From(await bank.ImportierenAsync(kontoId, new BankDatei(upload.Inhalt, upload.Dateiname), bestaetigung, cancellationToken));
    }

    [HttpGet("konten/{kontoId:guid}/zeilen", Name = "ListBankzeilen")]
    [EndpointSummary("Lists the lines of an account (open, cleared or all), newest first, with proposals for the open ones and the counts above them; cleared lines up to anzahl (100 without it), the rest counted in weitere.")]
    public async Task<Results<Ok<BankArbeitsliste>, ProblemHttpResult>> ListeAsync(Guid kontoId, [FromQuery] BankFilter? filter, [FromQuery] int? anzahl, CancellationToken cancellationToken) =>
        await bank.ListeAsync(kontoId, filter ?? BankFilter.Offen, anzahl, cancellationToken) is { } liste ? TypedResults.Ok(liste) : NichtGefunden();

    [HttpGet("konten/{kontoId:guid}/offene-posten", Name = "GetBankOffenePosten")]
    [EndpointSummary("Returns the open items of an account for the days its statements cover: lines not cleared, and Buchungen paid through the bank without a line.")]
    public async Task<Results<Ok<BankOffenePosten>, ProblemHttpResult>> OffenePostenAsync(Guid kontoId, CancellationToken cancellationToken) =>
        await bank.OffenePostenAsync(kontoId, cancellationToken) is { } posten ? TypedResults.Ok(posten) : NichtGefunden();

    [HttpGet("zeilen/{id:guid}", Name = "GetBankzeile")]
    [EndpointSummary("Returns one bank line with its parts, its assignments and the proposals for it.")]
    public async Task<Results<Ok<BankbewegungView>, ProblemHttpResult>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await bank.GetAsync(id, cancellationToken) is { } zeile ? TypedResults.Ok(zeile) : NichtGefunden();

    [HttpPost("zeilen/{id:guid}/suche", Name = "SearchBuchungenForBankzeile")]
    [EndpointSummary("Finds Buchungen that could take the line, by partner, Belegnummer or amount. Stores nothing.")]
    public async Task<Results<Ok<IReadOnlyList<BankBuchungTreffer>>, ProblemHttpResult>> SuchenAsync(Guid id, [FromBody] BankSucheAnfrage anfrage, CancellationToken cancellationToken) =>
        await bank.SuchenAsync(id, anfrage.Suche, cancellationToken) is { } treffer ? TypedResults.Ok(treffer) : NichtGefunden();

    [HttpPost("zuordnungen", Name = "AssignBankzeilen")]
    [EndpointSummary("Assigns lines to Buchungen as confirmed by the signed-in person, recording their payment through the books. All or none.")]
    public async Task<Results<Ok<IReadOnlyList<BankbewegungView>>, ValidationProblem, ProblemHttpResult>> ZuordnenAsync([FromBody] BankZuordnenAnfrage anfrage, CancellationToken cancellationToken) =>
        BankAnswers.From(await bank.ZuordnenAsync(anfrage.Zuordnungen ?? [], cancellationToken));

    [HttpPost("zeilen/{id:guid}/vorschlag", Name = "ProposeBuchungFromBankzeile")]
    [EndpointSummary("Puts a Vorschlag prepared from the line into the Eingang (origin Bank). Refused with what is missing when it is not complete.")]
    public async Task<Results<Ok<BankbewegungView>, ValidationProblem, ProblemHttpResult>> VorschlagAsync(Guid id, [FromBody] BankVorschlagEingabe eingabe, CancellationToken cancellationToken) =>
        BankAnswers.From(await bank.VorschlagAsync(id, eingabe, cancellationToken));

    [HttpPost("zeilen/{id:guid}/buchung", Name = "CreateBuchungFromBankzeile")]
    [EndpointSummary("Enters a Buchung for the line, paid through the bank on its day, confirmed by the signed-in person, and assigns the line to it. One transaction.")]
    public async Task<Results<Ok<BankbewegungView>, ValidationProblem, ProblemHttpResult>> BuchungAsync(Guid id, [FromBody] BankBuchungEingabe eingabe, CancellationToken cancellationToken) =>
        BankAnswers.From(await bank.BuchungErfassenAsync(id, eingabe, cancellationToken));

    [HttpPost("zeilen/{id:guid}/kein-geschaeftsfall", Name = "MarkBankzeileKeinGeschaeftsfall")]
    [EndpointSummary("Marks the line as no business transaction (private, transfer, other), optionally learning a rule from it.")]
    public async Task<Results<Ok<BankbewegungView>, ValidationProblem, ProblemHttpResult>> KeinGeschaeftsfallAsync(Guid id, [FromBody] KeinGeschaeftsfallEingabe eingabe, CancellationToken cancellationToken) =>
        BankAnswers.From(await bank.KeinGeschaeftsfallAsync(id, eingabe, cancellationToken));

    [HttpPost("zeilen/{id:guid}/rueckbuchung", Name = "PairBankzeileRueckbuchung")]
    [EndpointSummary("Pairs the line with the earlier one it reverses; a payment recorded through that one is taken back through the books first.")]
    public async Task<Results<Ok<BankbewegungView>, ValidationProblem, ProblemHttpResult>> RueckbuchungAsync(Guid id, [FromBody] RueckbuchungEingabe eingabe, CancellationToken cancellationToken) =>
        BankAnswers.From(await bank.RueckbuchungAsync(id, eingabe, cancellationToken));

    [HttpDelete("zeilen/{id:guid}/klaerung", Name = "UndoBankzeile")]
    [EndpointSummary("Takes back what cleared the line, while nothing of a closed year hangs on it (also when reported); the line is open again.")]
    public async Task<Results<Ok<BankbewegungView>, ValidationProblem, ProblemHttpResult>> ZuruecknehmenAsync(Guid id, [FromQuery] int? version, CancellationToken cancellationToken) =>
        BankAnswers.From(await bank.ZuruecknehmenAsync(id, version, cancellationToken));

    [HttpGet("regeln", Name = "ListBankregeln")]
    [EndpointSummary("Lists the rules learned from confirmed steps, with what each proposes.")]
    public async Task<Ok<IReadOnlyList<BankregelView>>> RegelnAsync(CancellationToken cancellationToken) =>
        TypedResults.Ok(await bank.RegelnAsync(cancellationToken));

    [HttpDelete("regeln/{id:guid}", Name = "DeleteBankregel")]
    [EndpointSummary("Deletes a learned rule; the change log keeps it.")]
    public async Task<Results<Ok<BankregelView>, ValidationProblem, ProblemHttpResult>> RegelLoeschenAsync(Guid id, [FromQuery] int? version, CancellationToken cancellationToken) =>
        BankAnswers.From(await bank.RegelLoeschenAsync(id, version, cancellationToken));

    private static ProblemHttpResult NichtGefunden() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Nicht gefunden",
            detail: "Dieses Konto oder diese Bankzeile gibt es in diesem Mandanten nicht (mehr).");
}
