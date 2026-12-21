namespace HumerBuchhaltung.Domain.Postfach;

/// <summary>Whose mailbox it is: the two services the application can read from.</summary>
public enum PostfachAnbieter
{
    /// <summary>A Microsoft account (outlook.com, Microsoft 365), read through Microsoft Graph.</summary>
    Microsoft,

    /// <summary>A Google account, read through the Gmail API.</summary>
    Google,
}

/// <summary>Whether the application can read a connected mailbox right now.</summary>
public enum PostfachStand
{
    Verbunden,

    /// <summary>The consent no longer holds (password changed, consent withdrawn, token expired); someone has to connect again.</summary>
    Gestoert,

    /// <summary>An administrator disconnected it; the token is gone.</summary>
    Getrennt,
}

/// <summary>What became of one attachment of a fetched mail.</summary>
public enum PostfachAnhangErgebnis
{
    /// <summary>Stored as a Beleg.</summary>
    Uebernommen,

    /// <summary>The same file is a Beleg of the Mandant already; nothing was stored.</summary>
    SchonVorhanden,

    /// <summary>The pre-check found it is no Beleg (terms and conditions, advertising); a person can take it over anyway.</summary>
    KeinBeleg,

    /// <summary>Not a PDF or picture the application stores, judged by its content.</summary>
    NichtUnterstuetzt,

    /// <summary>Larger than a Beleg may be.</summary>
    ZuGross,

    /// <summary>The mail had more attachments than the application takes from one mail.</summary>
    ZuViele,

    /// <summary>The mailbox no longer hands it out, or it is empty or damaged.</summary>
    NichtLesbar,

    /// <summary>A person moved its Beleg to another Mandant.</summary>
    Verschoben,
}

/// <summary>Whether the Belegerkennung still has to read the Beleg of an attachment.</summary>
public enum PostfachErkennung
{
    /// <summary>Nothing to read: no Beleg was stored, or it was a Beleg already.</summary>
    Keine,

    Ausstehend,

    Erledigt,

    /// <summary>Tried several times without a result; a person starts the recognition at the Beleg.</summary>
    Aufgegeben,
}

/// <summary>What kind of document the pre-check takes an attachment for.</summary>
public enum PostfachBelegArt
{
    Rechnung,
    Gutschrift,
    Kassenbon,
    Zahlungsbestaetigung,
    Mahnung,
    Lieferschein,
    Angebot,
    Agb,
    Werbung,
    Sonstiges,
}

/// <summary>How an attachment came to its Mandant.</summary>
public enum PostfachZuordnungsart
{
    /// <summary>It lay in the folder of the Mandant.</summary>
    Ordner,

    /// <summary>It lay in a folder shared by several Mandanten; the language model named the Mandant and the text of the document confirmed it.</summary>
    Modell,

    /// <summary>It lay in a shared folder and a person chose the Mandant.</summary>
    Person,
}

/// <summary>What the look at one mail of a shared folder ended in. Nothing else of the mail is kept with it.</summary>
public enum PostfachSichtungErgebnis
{
    /// <summary>No PDF or picture attached; the mail was not looked at any further.</summary>
    OhneAnhang,

    /// <summary>Nothing in it is a Beleg (private mail, advertising).</summary>
    KeinBeleg,

    /// <summary>Every Beleg in it went to its Mandant.</summary>
    Zugeordnet,

    /// <summary>At least one attachment waits for a person to choose its Mandant.</summary>
    ZuKlaeren,
}

/// <summary>Where an attachment of a shared folder stands that the application could not assign by itself.</summary>
public enum PostfachZuordnungStand
{
    Offen,

    /// <summary>A person chose its Mandant; it is a Beleg there.</summary>
    Zugeordnet,

    /// <summary>A person found it is no Beleg.</summary>
    Verworfen,
}
