using System.Globalization;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Veranlagung;

/// <summary>What a person sets for the Veranlagung of one year.</summary>
/// <param name="MobiliarVortragStart">
/// The carry-forward of ergonomic furniture from earlier years as the person knows it (for example from the last
/// Veranlagung before these books); null to take it from the year before.
/// </param>
/// <param name="TelearbeitVereinbart">From 2027: whether the work in the home rests on an agreement with the employer.</param>
public sealed record VeranlagungJahrData(decimal? MobiliarVortragStart, bool TelearbeitVereinbart, string? Notiz);

/// <summary>
/// The settings of the Arbeitnehmerveranlagung of one year of a Mandant: what cannot be read from the Lohnzettel, Buchungen
/// and Arbeitsmittel. At most one per Mandant and year; a year without one has the defaults (no start value, no agreement).
/// </summary>
/// <remarks><see cref="Version"/> starts at 1 and grows with every change; a save based on an older version is refused.</remarks>
public sealed class VeranlagungJahr : IBuchhaltungsdaten
{
    private VeranlagungJahr()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public int Jahr { get; private set; }

    /// <summary>The carry-forward of furniture into the year as entered; null to take it from the year before.</summary>
    public decimal? MobiliarVortragStart { get; private set; }

    /// <summary>From 2027: the work in the home rests on an agreement with the employer (§ 16 Abs. 1 Z 7a EStG).</summary>
    public bool TelearbeitVereinbart { get; private set; }

    public string? Notiz { get; private set; }

    public int Version { get; private set; }

    public string DisplayLabel => string.Create(CultureInfo.InvariantCulture, $"Veranlagung {Jahr}, Einstellungen");

    public static IReadOnlyList<FieldError> Validate(int jahr, VeranlagungJahrData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var check = new Checker()
            .Year("jahr", jahr)
            .Money("mobiliarVortragStart", data.MobiliarVortragStart, required: false)
            .Optional("notiz", data.Notiz, Limits.Note);
        if (data.MobiliarVortragStart is < 0m)
        {
            check.Add("mobiliarVortragStart", FieldErrorCode.OutOfRange);
        }

        return check.Errors;
    }

    /// <param name="data">An input that passed <see cref="Validate"/>.</param>
    public static VeranlagungJahr Create(Guid id, Guid mandantId, int jahr, VeranlagungJahrData data)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty)
        {
            throw new ArgumentException("The settings of a year need their ID and their Mandant.", nameof(id));
        }

        ThrowIfInvalid(Validate(jahr, data));
        var einstellungen = new VeranlagungJahr { Id = id, MandantId = mandantId, Jahr = jahr };
        einstellungen.Apply(data);
        einstellungen.Version = 1;
        return einstellungen;
    }

    /// <param name="data">An input that passed <see cref="Validate"/>.</param>
    public void Change(VeranlagungJahrData data)
    {
        ThrowIfInvalid(Validate(Jahr, data));
        Apply(data);
        Version++;
    }

    public VeranlagungJahrData ToData() => new(MobiliarVortragStart, TelearbeitVereinbart, Notiz);

    private void Apply(VeranlagungJahrData data)
    {
        MobiliarVortragStart = data.MobiliarVortragStart;
        TelearbeitVereinbart = data.TelearbeitVereinbart;
        Notiz = Checker.Clean(data.Notiz);
    }

    private static void ThrowIfInvalid(IReadOnlyList<FieldError> errors)
    {
        if (errors.Count > 0)
        {
            throw new ArgumentException(
                $"The settings are not valid ({string.Join(", ", errors.Select(error => $"{error.Field}: {error.Code}"))}); check the input with Validate first.");
        }
    }
}
