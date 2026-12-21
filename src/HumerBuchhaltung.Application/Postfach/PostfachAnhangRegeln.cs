using HumerBuchhaltung.Domain.Postfach;

namespace HumerBuchhaltung.Application.Postfach;

/// <summary>
/// One attachment of a mail as the rules see it: its position (from 1, embedded pictures not counted) and, when it is not
/// to be loaded at all, why (<see cref="Ergebnis"/>). Null means: load it and check its content.
/// </summary>
public sealed record PostfachAnhangAuswahl(int Nr, PostfachAnhangEintrag Eintrag, PostfachAnhangErgebnis? Ergebnis)
{
    public bool Laden => Ergebnis is null;
}

/// <summary>
/// Which attachments of a fetched mail are loaded, and from when on mails are fetched. Pure rules: what the mail claims
/// about the kind of a file decides nothing here, its content is checked after loading.
/// </summary>
public static class PostfachAnhangRegeln
{
    /// <summary>
    /// The attachments of one mail, in their order. A picture shown inside the text (a logo, a signature) is left out and
    /// not recorded. What is not a file (an attached mail, a link) is <see cref="PostfachAnhangErgebnis.NichtUnterstuetzt"/>;
    /// a file larger than <paramref name="maxBytes"/> by the size the mailbox states is
    /// <see cref="PostfachAnhangErgebnis.ZuGross"/> without being loaded; beyond <paramref name="maxAnhaenge"/> files to load
    /// each further one is <see cref="PostfachAnhangErgebnis.ZuViele"/>. An attachment without an identifier, or with one
    /// longer than can be kept, cannot be fetched again and is left out.
    /// </summary>
    public static IReadOnlyList<PostfachAnhangAuswahl> Waehlen(IReadOnlyList<PostfachAnhangEintrag> anhaenge, int maxAnhaenge, long maxBytes)
    {
        ArgumentNullException.ThrowIfNull(anhaenge);
        var auswahl = new List<PostfachAnhangAuswahl>();
        var zuLaden = 0;
        foreach (var anhang in anhaenge)
        {
            if (anhang.Eingebettet || !KennungPasst(anhang.Kennung, PostfachAnhang.AnhangKennungMaxLength))
            {
                continue;
            }

            PostfachAnhangErgebnis? ergebnis = !anhang.IstDatei ? PostfachAnhangErgebnis.NichtUnterstuetzt
                : anhang.Groesse > maxBytes ? PostfachAnhangErgebnis.ZuGross
                : zuLaden >= maxAnhaenge ? PostfachAnhangErgebnis.ZuViele
                : null;
            if (ergebnis is null)
            {
                zuLaden++;
            }

            auswahl.Add(new PostfachAnhangAuswahl(auswahl.Count + 1, anhang, ergebnis));
        }

        return auswahl;
    }

    /// <summary>
    /// Whether an attachment of a shared folder is looked at at all: a file (not embedded) that the mailbox states to be a
    /// PDF or a picture the application stores (JPEG, PNG, WebP), by its media type or the extension of its name. Nothing
    /// else is loaded from a mailbox that holds private mail too; what is loaded is checked by its content afterwards.
    /// </summary>
    public static bool PdfOderBild(PostfachAnhangEintrag anhang)
    {
        ArgumentNullException.ThrowIfNull(anhang);
        if (anhang.Eingebettet || !anhang.IstDatei)
        {
            return false;
        }

        var medientyp = anhang.Medientyp?.Split(';')[0].Trim().ToLowerInvariant();
        if (medientyp is "application/pdf" or "image/jpeg" or "image/jpg" or "image/pjpeg" or "image/png" or "image/webp")
        {
            return true;
        }

        var endung = Path.GetExtension(anhang.Dateiname?.Trim() ?? string.Empty).ToLowerInvariant();
        return endung is ".pdf" or ".jpg" or ".jpeg" or ".png" or ".webp";
    }

    /// <summary>Whether an identifier of the provider can be kept to find the mail or attachment again.</summary>
    public static bool KennungPasst(string? kennung, int maxLength) =>
        !string.IsNullOrWhiteSpace(kennung) && kennung.Length <= maxLength;

    /// <summary>The first moment of the day „Abholen ab“ in the given time zone (Austrian time in operation).</summary>
    public static DateTimeOffset Ab(DateOnly abholenAb, TimeZoneInfo zeitzone)
    {
        ArgumentNullException.ThrowIfNull(zeitzone);
        var mitternacht = abholenAb.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);

        // Midnight is never skipped by a change of the clocks in Austria; elsewhere the next valid moment counts.
        while (zeitzone.IsInvalidTime(mitternacht))
        {
            mitternacht = mitternacht.AddMinutes(30);
        }

        return new DateTimeOffset(mitternacht, zeitzone.GetUtcOffset(mitternacht));
    }

    /// <summary>The first moment of the calendar month <paramref name="jetzt"/> lies in, in the given time zone.</summary>
    public static DateTimeOffset Monatsbeginn(DateTimeOffset jetzt, TimeZoneInfo zeitzone)
    {
        ArgumentNullException.ThrowIfNull(zeitzone);
        var lokal = TimeZoneInfo.ConvertTime(jetzt, zeitzone);
        return Ab(new DateOnly(lokal.Year, lokal.Month, 1), zeitzone);
    }

    /// <summary>Whether something of the attachment was not taken over and a person should look at it.</summary>
    public static bool ZuKlaeren(PostfachAnhangErgebnis ergebnis) => ergebnis
        is PostfachAnhangErgebnis.KeinBeleg
        or PostfachAnhangErgebnis.NichtUnterstuetzt
        or PostfachAnhangErgebnis.ZuGross
        or PostfachAnhangErgebnis.ZuViele
        or PostfachAnhangErgebnis.NichtLesbar;
}
