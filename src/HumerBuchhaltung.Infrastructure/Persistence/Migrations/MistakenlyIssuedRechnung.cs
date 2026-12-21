using System.Globalization;

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <summary>
/// The statement of the migration <c>RemoveMistakenlyIssuedRechnung</c>, apart from it so that a test can run it against an
/// invoice of its own. It belongs to that one migration and is not a function of the application: nothing else calls it.
/// </summary>
/// <remarks>
/// <para>
/// It removes one issued invoice as if it had never been issued: the invoice and its lines, the Einnahme-Buchung issuing
/// booked with its lines, and the entry of its generated PDF among the Belege; the Vermittlungsfälle it settled are open
/// again. The stored file of the PDF stays in the document store, unused, and the change log keeps every entry about the
/// invoice – it is append-only.
/// </para>
/// <para>
/// It acts only when everything is exactly as on the day of the decision: the invoice is issued under the expected number,
/// not taken over, unpaid and never reminded of; it is the last number of its year, nothing cancels or corrects it; its
/// Buchung is confirmed but neither paid, reported nor festgeschrieben, its year is not closed, and nothing else refers to the
/// Buchung or the PDF. Otherwise it changes nothing. Should the database refuse a statement after all, everything it did is
/// rolled back and the migration still succeeds: a deployment never fails because of this correction, and whether it took
/// effect is checked afterwards.
/// </para>
/// </remarks>
internal static class MistakenlyIssuedRechnung
{
    public static string RemoveSql(Guid mandantId, Guid rechnungId, string nummer)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nummer);
        if (nummer.Contains('\'', StringComparison.Ordinal))
        {
            throw new ArgumentException("The number goes into the statement as a literal and must not contain a quote.", nameof(nummer));
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"""
            DECLARE @mandant uniqueidentifier = '{mandantId:D}';
            DECLARE @rechnung uniqueidentifier = '{rechnungId:D}';
            DECLARE @buchung uniqueidentifier, @beleg uniqueidentifier, @jahr int, @laufend int;

            SELECT @buchung = [BuchungId], @beleg = [BelegId], @jahr = [NummerJahr], @laufend = [NummerLaufend]
            FROM [core].[Rechnungen]
            WHERE [Id] = @rechnung AND [MandantId] = @mandant
              AND [Art] = N'Rechnung' AND [Status] = N'Ausgestellt' AND [Nummer] = N'{nummer}'
              AND [Uebernommen] = 0 AND [BezahltAm] IS NULL AND [LetzteErinnerungAm] IS NULL
              AND [NummerLaufend] IS NOT NULL;

            IF @buchung IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM [core].[Rechnungen]
                               WHERE [MandantId] = @mandant AND [Id] <> @rechnung
                                 AND ([StornoVonId] = @rechnung OR [KorrekturVonId] = @rechnung
                                      OR ([NummerJahr] = @jahr AND [NummerLaufend] > @laufend)))
               AND EXISTS (SELECT 1 FROM [core].[Buchungen]
                           WHERE [MandantId] = @mandant AND [Id] = @buchung
                             AND [Status] = N'Geprueft' AND [Zahlungsdatum] IS NULL AND [MeldungId] IS NULL AND [StornoVonId] IS NULL)
               AND NOT EXISTS (SELECT 1 FROM [core].[Buchungen] WHERE [MandantId] = @mandant AND [StornoVonId] = @buchung)
               AND NOT EXISTS (SELECT 1 FROM [core].[AbgeschlosseneJahre] WHERE [MandantId] = @mandant AND [Jahr] >= @jahr)
               AND NOT EXISTS (SELECT 1 FROM [core].[Belege] WHERE [MandantId] = @mandant AND [BuchungId] = @buchung AND ([Id] <> @beleg OR @beleg IS NULL))
               AND NOT EXISTS (SELECT 1 FROM [core].[Bankzuordnungen] WHERE [MandantId] = @mandant AND ([BuchungId] = @buchung OR [RechnungId] = @rechnung))
               AND NOT EXISTS (SELECT 1 FROM [core].[Bankbewegungen] WHERE [MandantId] = @mandant AND [VorschlagBuchungId] = @buchung)
               AND NOT EXISTS (SELECT 1 FROM [core].[NichtDoppelt] WHERE [MandantId] = @mandant AND ([BuchungId] = @buchung OR [AndereBuchungId] = @buchung))
               AND NOT EXISTS (SELECT 1 FROM [core].[AssistentKarten] WHERE [MandantId] = @mandant AND [BuchungId] = @buchung)
               AND NOT EXISTS (SELECT 1 FROM [core].[UebernahmeZeilen] WHERE [MandantId] = @mandant AND [BuchungId] = @buchung)
               AND NOT EXISTS (SELECT 1 FROM [core].[Vermittlungsfaelle] WHERE [MandantId] = @mandant AND [GutschriftBuchungId] = @buchung)
            BEGIN
                -- All or nothing, inside the transaction of the migration when there is one.
                DECLARE @eigene bit = 0;
                IF @@TRANCOUNT = 0
                BEGIN
                    BEGIN TRANSACTION;
                    SET @eigene = 1;
                END
                ELSE
                    SAVE TRANSACTION RemoveRechnung;

                BEGIN TRY
                    UPDATE [core].[Vermittlungsfaelle]
                    SET [RechnungId] = NULL, [Version] = [Version] + 1
                    WHERE [MandantId] = @mandant AND [RechnungId] = @rechnung;

                    -- Its lines go with it (cascade); then nothing names the PDF and the Buchung any more.
                    DELETE FROM [core].[Rechnungen] WHERE [MandantId] = @mandant AND [Id] = @rechnung;

                    IF @beleg IS NOT NULL
                    BEGIN
                        DELETE FROM [core].[BelegErkennungen] WHERE [MandantId] = @mandant AND [BelegId] = @beleg;
                        DELETE FROM [core].[Belege] WHERE [MandantId] = @mandant AND [Id] = @beleg;
                    END

                    -- Its lines go with it (cascade).
                    DELETE FROM [core].[Buchungen] WHERE [MandantId] = @mandant AND [Id] = @buchung;

                    IF @eigene = 1
                        COMMIT TRANSACTION;
                END TRY
                BEGIN CATCH
                    IF @eigene = 1
                        ROLLBACK TRANSACTION;
                    ELSE IF XACT_STATE() = 1
                        ROLLBACK TRANSACTION RemoveRechnung;
                    ELSE
                        THROW;
                END CATCH
            END
            """);
    }
}
