namespace HumerBuchhaltung.Application.Start;

/// <summary>
/// The one step that helps most right now, as the main user accepted it in the prototype: first what
/// is prepared and only needs a confirmation (Eingang), then Belege to review, then a deadline that is
/// close or passed, then expected Buchungen that are missing, then Buchungen without Beleg; with none
/// of these everything is done.
/// </summary>
public static class NaechsterSchrittRegel
{
    /// <summary>A deadline this close (in days), or passed, moves ahead of missing Buchungen.</summary>
    public const int FristBaldTage = 14;

    /// <param name="naechsteFrist">The earliest deadline not met, if any.</param>
    public static NaechsterSchritt Bestimme(int eingang, int belege, Frist? naechsteFrist, int fehlend, int ohneBeleg) =>
        eingang > 0 ? NaechsterSchritt.Eingang
        : belege > 0 ? NaechsterSchritt.Belege
        : naechsteFrist is { TageBis: <= FristBaldTage } ? NaechsterSchritt.Frist
        : fehlend > 0 ? NaechsterSchritt.Fehlend
        : ohneBeleg > 0 ? NaechsterSchritt.OhneBeleg
        : NaechsterSchritt.Erledigt;
}
