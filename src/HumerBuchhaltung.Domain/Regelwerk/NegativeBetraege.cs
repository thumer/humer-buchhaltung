namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// How a negative total of a Kennzahl is reported in the Umsatzsteuervoranmeldung. Changes of the Entgelt (credit notes,
/// Stornos, § 16 UStG) are netted in the Kennzahl they concern; only what stays negative in the period is moved:
/// <list type="number">
/// <item>A Bemessungsgrundlage (000, 001, 021, 022, 029, 070, 072) with a negative total is reported as zero. Where it has a
/// tax column (022, 029, 072), its tax goes into Kennzahl 090 („Sonstige Berichtigungen“), with its minus.</item>
/// <item>A part of a total (021, 022, 029 of 000; 072 of 070, <see cref="UvaKennzahl.TeilVon"/>) reported as zero gives the
/// whole the changes of the Entgelt only as far as it absorbs them: the whole is raised by what the part was below zero.
/// The rest is reported nowhere; for a part without tax (021) it has no effect on the payment.</item>
/// <item>A Vorsteuer Kennzahl (060, 065) with a negative total is reported as zero, the amount in Kennzahl 067 („Berichtigung
/// gemäß § 16“) with the sign turned: a plus there lowers the Vorsteuer.</item>
/// </list>
/// Kennzahl 095 never changes: what leaves a Kennzahl enters 090 or 067, which count the same way.
/// <para>
/// Sources, read on 1 December 2026: BMF, „Entgeltsänderungen in der Umsatzsteuervoranmeldung“ (the principles agreed with
/// the Kammer der Wirtschaftstreuhänder and the Wirtschaftskammer on 14 April 2003, with examples;
/// https://www.bmf.gv.at/dam/jcr:ca70136e-2995-41e6-8936-ca23e7582b01/Entgeltsaenderungen_in_der_Umsatzsteuervoranmeldung.pdf):
/// „Ergibt sich rechnerisch bei einer Kennzahl eine negative Bemessungsgrundlage, so ist bei dieser Kennzahl der Wert Null
/// einzutragen und der negative Betrag als Berichtigung des Steuerbetrages zu erfassen. Für die Berichtigung von Vorsteuer
/// steht die Kennzahl 067 (Berichtigung gemäß § 16), für die Berichtigung von Umsatzsteuer steht die Kennzahl 090 (Sonstige
/// Berichtigungen) zur Verfügung.“ and „… die Angabe von Vorzeichen in der UVA nur bei den Kennzahlen 063, 067 und 090
/// zulässig ist.“ Its examples: 000 reduced only by what 029 absorbed, the tax of the rest in 090; 021 set to zero and the
/// rest „weder in der KZ 000 noch in der KZ 021 zu erfassen“; on the side of the recipient the Vorsteuer Kennzahl 082 netted
/// first, a negative rest as zero there and in 067 – „Entgeltsänderungen bei den innergemeinschaftlichen Erwerben (KZ 070 –
/// KZ 075) sind analog darzustellen!“ The same sentence is in the Ausfüllhilfe zur U 30 für 2026, Version vom 20.08.2025
/// (https://formulare.bmf.gv.at/service/formulare/inter-Steuern/pdfd/2026/U30a.pdf). That 060 and 065 are netted and only a
/// negative rest goes into 067 is read from the example for 082 and from the fixed sign of 060; the note states it for 082.
/// </para>
/// </summary>
public static class NegativeBetraege
{
    /// <summary>
    /// The figures of a period by these rules. Kennzahlen of other roles are taken as they are; a form without 090 or 067
    /// (only built in tests) is taken as calculated. Applying it a second time changes nothing, so figures stored with these
    /// rules read the same, and figures stored before them read as they would be reported now.
    /// </summary>
    public static IReadOnlyList<UvaKennzahlWert> Anwenden(IReadOnlyList<UvaKennzahlWert> werte)
    {
        ArgumentNullException.ThrowIfNull(werte);
        var liste = werte.ToList();
        var umsatzsteuer = liste.FindIndex(wert => wert.Kennzahl.Role == UvaKennzahlRole.UmsatzsteuerBerichtigung);
        var vorsteuer = liste.FindIndex(wert => wert.Kennzahl.Role == UvaKennzahlRole.VorsteuerBerichtigung);
        if (umsatzsteuer < 0 || vorsteuer < 0)
        {
            return liste;
        }

        var steuer = (Betrag: 0m, Posten: new List<UvaPosten>());
        var vorsteuerKorrektur = (Betrag: 0m, Posten: new List<UvaPosten>());
        var anhebung = new Dictionary<string, decimal>(StringComparer.Ordinal);

        // Parts first: what they cannot absorb raises their whole.
        foreach (var index in Enumerable.Range(0, liste.Count).OrderBy(index => liste[index].Kennzahl.TeilVon is null ? 1 : 0))
        {
            var wert = liste[index];
            switch (wert.Kennzahl.Role)
            {
                case UvaKennzahlRole.Bemessungsgrundlage or UvaKennzahlRole.BemessungsgrundlageMitSteuer:
                    var betrag = wert.Amount + anhebung.GetValueOrDefault(wert.Nummer);
                    if (betrag < 0m)
                    {
                        steuer.Betrag += wert.Steuer ?? 0m;
                        steuer.Posten.AddRange(wert.SteuerPosten);
                        if (wert.Kennzahl.TeilVon is { } ganzes)
                        {
                            anhebung[ganzes] = anhebung.GetValueOrDefault(ganzes) - betrag;
                        }

                        liste[index] = wert with
                        {
                            Amount = 0m,
                            Steuer = wert.Steuer is null ? null : 0m,
                            RechnerischBetrag = wert.RechnerischBetrag ?? wert.Amount,
                            RechnerischSteuer = wert.RechnerischSteuer ?? wert.Steuer,
                        };
                    }
                    else if (betrag != wert.Amount)
                    {
                        liste[index] = wert with { Amount = betrag, RechnerischBetrag = wert.RechnerischBetrag ?? wert.Amount };
                    }

                    break;
                case UvaKennzahlRole.Vorsteuer when wert.Amount < 0m:
                    vorsteuerKorrektur.Betrag -= wert.Amount;
                    vorsteuerKorrektur.Posten.AddRange(wert.Posten.Select(posten => posten with { Amount = -posten.Amount }));
                    liste[index] = wert with { Amount = 0m, RechnerischBetrag = wert.RechnerischBetrag ?? wert.Amount };
                    break;
                default:
                    break;
            }
        }

        liste[umsatzsteuer] = Dazu(liste[umsatzsteuer], steuer.Betrag, steuer.Posten);
        liste[vorsteuer] = Dazu(liste[vorsteuer], vorsteuerKorrektur.Betrag, vorsteuerKorrektur.Posten);
        return liste;
    }

    /// <summary>A correction with what moved into it in this pass added to what it had.</summary>
    private static UvaKennzahlWert Dazu(UvaKennzahlWert korrektur, decimal betrag, List<UvaPosten> posten) =>
        betrag == 0m && posten.Count == 0 ? korrektur : korrektur with { Amount = korrektur.Amount + betrag, Posten = [.. korrektur.Posten, .. posten] };
}
