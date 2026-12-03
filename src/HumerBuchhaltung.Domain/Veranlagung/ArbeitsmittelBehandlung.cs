using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Veranlagung;

/// <summary>How a piece of work equipment counts in the Arbeitnehmerveranlagung.</summary>
public enum ArbeitsmittelBehandlung
{
    /// <summary>Depreciated over its useful life by the plan of the Anlagen (§ 16 Abs. 1 Z 8 EStG with § 7 EStG).</summary>
    Abschreibung,

    /// <summary>Deducted in full in the year it was put into use: geringwertig, or a useful life of one year.</summary>
    Sofortabzug,

    /// <summary>Ergonomic furniture: never depreciated, counts with its cost in the year it was put into use (§ 16 Abs. 1 Z 7a EStG).</summary>
    Mobiliar,
}

/// <summary>The one place that decides how a piece of work equipment counts; the calculation uses it, and so does the application.</summary>
public static class ArbeitsmittelBehandlungen
{
    /// <param name="regelwerk">The rules of the year the equipment was put into use.</param>
    /// <param name="zeile">The line of the equipment.</param>
    /// <param name="anschaffungskosten">The gross cost; the limit for geringwertige Wirtschaftsgüter is checked on it.</param>
    /// <param name="nutzungsdauerJahre">The useful life in whole years.</param>
    public static ArbeitsmittelBehandlung Fuer(Jahresregelwerk regelwerk, VeranlagungZeile zeile, decimal anschaffungskosten, int nutzungsdauerJahre)
    {
        ArgumentNullException.ThrowIfNull(regelwerk);
        return zeile == VeranlagungZeile.ErgonomischesMobiliar
            ? ArbeitsmittelBehandlung.Mobiliar
            : regelwerk.GeringwertigeWirtschaftsgueter.IsGeringwertig(anschaffungskosten) || nutzungsdauerJahre == 1
                ? ArbeitsmittelBehandlung.Sofortabzug
                : ArbeitsmittelBehandlung.Abschreibung;
    }
}
