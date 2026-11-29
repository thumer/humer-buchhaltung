using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api.Auth;

/// <summary>Answers that several controllers around accounts give in the same words.</summary>
internal static class AccountAnswers
{
    /// <summary>Too many wrong passwords in a row: the account waits a while before it checks again.</summary>
    public static ProblemHttpResult LockedOut() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Vorübergehend gesperrt",
            detail: "Zu viele Fehlversuche. Bitte später erneut versuchen.");

    /// <summary>What a new password lacks, one German sentence per kind of problem.</summary>
    public static string[] PasswordMessages(IEnumerable<PasswordProblem> problems) =>
        [.. problems.Select(PasswordMessage).Distinct()];

    private static string PasswordMessage(PasswordProblem problem) => problem switch
    {
        PasswordProblem.TooShort =>
            $"Das Passwort muss mindestens {IdentitySetup.MinimumPasswordLength} Zeichen lang sein.",
        PasswordProblem.TooFewDifferentCharacters =>
            "Das Passwort muss mindestens vier verschiedene Zeichen enthalten.",
        PasswordProblem.Other => "Das Passwort erfüllt die Anforderungen nicht.",
        _ => throw UnexpectedOutcome.Of(problem),
    };
}
