namespace HumerBuchhaltung.Domain.Assistent;

/// <summary>
/// Which of the deployed language models a call goes to: the one of the Assistent, or the cheap one for small decisions
/// made in great number (whether an attachment from the mailbox is a Beleg). Recorded with the tokens of the call, because
/// the two have different prices.
/// </summary>
public enum ModellStufe
{
    Standard,
    Guenstig,
}
