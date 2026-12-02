using HumerBuchhaltung.Domain.Steuerwissen;

namespace HumerBuchhaltung.Application.Steuerwissen;

/// <summary>
/// The service outside that reads the text of a scanned document page by page (Azure AI Content Understanding in operation,
/// a stand-in with invented text in demo mode). It only reads: what it returns is text with its page numbers, never an
/// answer and never a calculated amount. The Unterlage it becomes is marked as recognised, to be checked against the original.
/// </summary>
/// <remarks>
/// An implementation never writes the content of a document or a recognised text into a log: only the Unterlage ID, the
/// operation ID of the service, durations, page counts and status codes.
/// </remarks>
public interface ITexterkennung
{
    /// <summary>Whether recognition is set up; when not, a scan is refused at the upload as before.</summary>
    bool IsAvailable { get; }

    Task<TexterkennungAntwort> ErkennenAsync(TexterkennungEingabe eingabe, CancellationToken cancellationToken);
}

/// <summary>A stored document to read: at most <paramref name="MaxSeiten"/> pages of it are read and charged.</summary>
public sealed record TexterkennungEingabe(Guid UnterlageId, string MediaType, ReadOnlyMemory<byte> Inhalt, int MaxSeiten);

/// <summary>The text of one page as the service gives it (Markdown), with the number of the page in the document.</summary>
public sealed record ErkannteSeite(int Nummer, string Markdown);

/// <summary>
/// The pages read, or why there are none. <paramref name="BerechneteSeiten"/> is what the service counts (and charges);
/// <paramref name="Quelle"/> names service and analyzer.
/// </summary>
public sealed record TexterkennungAntwort(IReadOnlyList<ErkannteSeite> Seiten, int BerechneteSeiten, string? Quelle, TexterkennungProblem? Problem)
{
    public static TexterkennungAntwort Ok(IReadOnlyList<ErkannteSeite> seiten, int berechneteSeiten, string quelle) => new(seiten, berechneteSeiten, quelle, null);

    public static TexterkennungAntwort Failed(TexterkennungProblem problem) => new([], 0, null, problem);
}
