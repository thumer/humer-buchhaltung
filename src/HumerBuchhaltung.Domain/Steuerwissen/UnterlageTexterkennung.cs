namespace HumerBuchhaltung.Domain.Steuerwissen;

/// <summary>
/// Where the text recognition of a scanned PDF stands. A Unterlage with a text layer or a typed text has none
/// (<see cref="UnterlageFassung.Texterkennung"/> is null).
/// </summary>
public enum UnterlageTexterkennung
{
    /// <summary>The file is stored without sections; its text is read in the background.</summary>
    Wartet,

    /// <summary>The text was recognised and cut into sections; it is to be checked against the original.</summary>
    Erkannt,

    /// <summary>No text came back (see <see cref="UnterlageFassung.TexterkennungProblem"/>); „Neu vorbereiten“ tries again.</summary>
    Fehlgeschlagen,
}

/// <summary>Why a text recognition gave no text; each has a sentence the person can act on.</summary>
public enum TexterkennungProblem
{
    /// <summary>No service is set up for reading scans.</summary>
    NichtEingerichtet,

    /// <summary>The service refused the request (permissions, analyzer, settings); an administrator has to look.</summary>
    Abgelehnt,

    /// <summary>The service refused the file as too large or of a kind it does not read.</summary>
    ZuGross,

    /// <summary>The service did not answer or answered with a server error; trying later may help.</summary>
    NichtErreichbar,

    /// <summary>The service took longer than allowed.</summary>
    ZeitUeberschritten,

    /// <summary>The document has more pages than one recognition reads.</summary>
    ZuVieleSeiten,

    /// <summary>The pages of the month are used up (of the Mandant, or of the general Unterlagen).</summary>
    LimitErreicht,

    /// <summary>The service read the pages but found no text in them.</summary>
    KeinText,

    /// <summary>The recognised text gives more sections than one version may have.</summary>
    ZuUmfangreich,
}
