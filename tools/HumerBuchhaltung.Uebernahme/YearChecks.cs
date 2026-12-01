namespace HumerBuchhaltung.Uebernahme;

/// <summary>
/// Checks across all rows of a year: a negative row that cancels an earlier one (Storno) and the
/// row issued again afterwards, rows that look booked twice, and rows that may be one Beleg.
/// </summary>
internal static class YearChecks
{
    private const string StornoWord = "storno";

    /// <param name="transactions">All transactions of the year, in the order of quarter, sheet and row.</param>
    public static void Run(IReadOnlyList<RowTransaction> transactions)
    {
        ArgumentNullException.ThrowIfNull(transactions);
        LinkStornos(transactions);
        MarkDuplicates(transactions);
        MarkSameDayAndPartner(transactions);
    }

    /// <summary>
    /// A negative row is the Storno of exactly one earlier row with the same kind, block, partner
    /// and period whose amounts it negates. Only a unique match is linked; anything else stays a
    /// plain transaction with a note, so that no link is guessed.
    /// </summary>
    private static void LinkStornos(IReadOnlyList<RowTransaction> transactions)
    {
        for (var index = 0; index < transactions.Count; index++)
        {
            var storno = transactions[index];
            var saysStorno = storno.Text?.Contains(StornoWord, StringComparison.OrdinalIgnoreCase) == true;
            if (storno.Netto >= 0 && storno.Umsatzsteuer >= 0)
            {
                if (saysStorno)
                {
                    storno.Note(HinweisCode.StornoOhneOriginal);
                }

                continue;
            }

            var originals = transactions.Take(index)
                .Where(original => SameSeries(original, storno)
                    && original.Netto == -storno.Netto
                    && original.Umsatzsteuer == -storno.Umsatzsteuer
                    && original.Netto > 0
                    && original.StorniertDurch is null
                    && (storno.Leistung is null || original.Leistung is null || storno.Leistung.Bis == original.Leistung.Bis))
                .ToList();
            if (originals.Count != 1)
            {
                storno.Note(saysStorno ? HinweisCode.StornoOhneOriginal : HinweisCode.NegativerBetrag);
                continue;
            }

            var cancelled = originals[0];
            storno.StornoVon = cancelled.Key;
            cancelled.StorniertDurch = storno.Key;
            storno.Note(HinweisCode.StornoErkannt, [cancelled.Key]);

            if (cancelled.Leistung is null)
            {
                continue;
            }

            var reissued = transactions.Skip(index + 1)
                .Where(again => SameSeries(again, storno)
                    && again.Netto > 0
                    && again.Ersetzt is null
                    && again.Leistung?.Bis == cancelled.Leistung.Bis)
                .ToList();
            if (reissued.Count == 1)
            {
                reissued[0].Ersetzt = cancelled.Key;
                cancelled.ErsetztDurch = reissued[0].Key;
                reissued[0].Note(HinweisCode.Neuausstellung, [cancelled.Key, storno.Key]);
            }
        }
    }

    private static void MarkDuplicates(IReadOnlyList<RowTransaction> transactions)
    {
        var groups = transactions.GroupBy(transaction => (
            transaction.Abschnitt,
            transaction.PartnerKey,
            transaction.Datum,
            Text: transaction.Text is null ? null : PartnerName.Normalize(transaction.Text),
            transaction.Netto,
            transaction.Umsatzsteuer));
        foreach (var group in groups.Where(group => group.Count() > 1))
        {
            foreach (var transaction in group)
            {
                transaction.Note(HinweisCode.MoeglichesDuplikat, Others(group, transaction));
            }
        }
    }

    private static void MarkSameDayAndPartner(IReadOnlyList<RowTransaction> transactions)
    {
        var groups = transactions
            .Where(transaction => transaction.Abschnitt == Abschnitt.Ausgaben && transaction.PartnerKey is not null)
            .GroupBy(transaction => (transaction.PartnerKey, transaction.Datum));
        foreach (var group in groups.Where(group => group.Count() > 1))
        {
            foreach (var transaction in group.Where(transaction => transaction.Hinweise.All(hinweis => hinweis.Code != HinweisCode.MoeglichesDuplikat)))
            {
                transaction.Note(HinweisCode.GleicherTagUndPartner, Others(group, transaction));
            }
        }
    }

    private static bool SameSeries(RowTransaction left, RowTransaction right) =>
        left.Art == right.Art
        && left.Abschnitt == right.Abschnitt
        && left.Anlage == right.Anlage
        && left.PartnerKey is not null
        && left.PartnerKey == right.PartnerKey;

    private static List<string> Others(IEnumerable<RowTransaction> group, RowTransaction transaction) =>
        [.. group.Where(other => !ReferenceEquals(other, transaction)).Select(other => other.Key)];
}
