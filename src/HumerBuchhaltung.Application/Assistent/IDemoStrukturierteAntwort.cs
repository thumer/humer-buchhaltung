namespace HumerBuchhaltung.Application.Assistent;

/// <summary>
/// Demo mode: the answer of the stand-in for one kind of structured answer, by <see cref="StrukturierteAnfrage.SchemaName"/>.
/// A part of the application that asks for structured answers registers one (as a singleton), so that its demo runs
/// without a network; without one the stand-in answers „not set up“.
/// </summary>
public interface IDemoStrukturierteAntwort
{
    string SchemaName { get; }

    /// <summary>JSON that follows the schema of the request, deterministic for the same input.</summary>
    string Antworten(StrukturierteAnfrage anfrage);
}
