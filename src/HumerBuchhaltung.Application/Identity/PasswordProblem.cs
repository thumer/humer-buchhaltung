namespace HumerBuchhaltung.Application.Identity;

/// <summary>Why a new password was refused; the Api turns it into the sentence the person reads.</summary>
public enum PasswordProblem
{
    TooShort,

    TooFewDifferentCharacters,

    /// <summary>Any other rule of the password check.</summary>
    Other,
}
