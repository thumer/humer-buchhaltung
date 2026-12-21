using System.Buffers.Text;
using System.Globalization;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Assistent;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Backup;
using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Eigenverbrauch;
using HumerBuchhaltung.Domain.Fahrten;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Uebernahmen;
using HumerBuchhaltung.Domain.Vermittlung;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HumerBuchhaltung.Infrastructure.Audit;

/// <summary>
/// Writes the change log. Whenever data is saved, one <see cref="AuditEntry"/> per changed
/// record is added to the same save, so that a change and its entry succeed or fail together.
/// </summary>
/// <remarks>
/// Every kind of record needs a rule in <see cref="Describe"/>: what it is called, which
/// Mandant it belongs to and which fields are recorded. A record without a rule makes the
/// save fail, so that nothing new can be stored unnoticed. Secrets (password hashes, keys,
/// tokens) are never recorded.
/// </remarks>
internal sealed class AuditInterceptor(IActorProvider actors, TimeProvider time) : SaveChangesInterceptor
{
    private const int ValueMaxLength = 500;

    // Technical side tables of the sign-in. What matters about them shows on the user:
    // "second factor enabled", "password changed".
    private static readonly HashSet<Type> Unrecorded =
    [
        typeof(IdentityUserToken<Guid>),
        typeof(IdentityUserClaim<Guid>),
        typeof(IdentityUserLogin<Guid>),

        // A completed backup is itself a line of a log.
        typeof(BackupRun),

        // The last Prüflauf of a scope is a log line too (when, by whom, what it found), overwritten by every run; recording it
        // would add an entry each time someone opens the Prüfung. What a person decides there is recorded (Pruefentscheidung).
        typeof(Domain.Pruefung.Prueflauf),

        // The tokens of one call of the language model are a log line as well; the answer they belong to is recorded.
        typeof(AssistentVerbrauch),

        // The sections of a Unterlage are derived from its stored file and never changed but for their vector; the Unterlage
        // is recorded. The use of the model for what belongs to no Mandant is a log line like the one above.
        typeof(Domain.Steuerwissen.UnterlageAbschnitt),
        typeof(Domain.Steuerwissen.MandantUnterlageAbschnitt),
        typeof(Domain.Steuerwissen.AllgemeinerVerbrauch),

        // What became of an attachment from the mailbox is a line of the record of that fetch. What a person does with it
        // shows elsewhere: the Beleg that is created, deleted or moved, and the mail that is ticked off (below).
        typeof(Domain.Postfach.PostfachAnhang),

        // That a mail of a shared folder was looked at is a line of that record as well, and holds nothing of the mail.
        typeof(Domain.Postfach.PostfachSichtung),
    ];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result) =>
        throw new NotSupportedException("Save asynchronously: the change log is written in SaveChangesAsync.");

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } context)
        {
            await RecordAsync(context, cancellationToken);
        }

        return result;
    }

    private async Task RecordAsync(DbContext context, CancellationToken cancellationToken)
    {
        var changed = context.ChangeTracker.Entries()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();

        if (changed.Any(entry => entry.Entity is AuditEntry && entry.State != EntityState.Added))
        {
            throw new InvalidOperationException("Entries of the change log are never changed or deleted.");
        }

        await EnsureReportedStaysAsync(context, changed, cancellationToken);
        await UebernommenBleibtStehen.EnsureAsync(context, changed, cancellationToken);
        await AusgestelltBleibtStehen.EnsureAsync(context, changed, cancellationToken);
        await AbgeschlossenBleibtStehen.EnsureAsync(context, changed, cancellationToken);
        var names = await NameLookup.LoadAsync(context, changed, cancellationToken);
        var actor = actors.Current;
        var now = time.GetUtcNow();

        foreach (var entry in changed)
        {
            if (entry.Entity is AuditEntry || Unrecorded.Contains(entry.Metadata.ClrType))
            {
                continue;
            }

            var description = entry.Entity switch
            {
                IStammdaten stammdaten => await DescribeStammdatenAsync(context, entry, stammdaten, cancellationToken),
                IBuchhaltungsdaten => await DescribeBuchhaltungAsync(context, entry, cancellationToken),
                _ => Describe(entry, names),
            }
            ?? throw new InvalidOperationException(
                $"No change-log rule for '{entry.Metadata.ClrType.Name}'. Add one to {nameof(AuditInterceptor)}.{nameof(Describe)}.");

            if (description.Changes.Count == 0)
            {
                continue;
            }

            context.Add(AuditEntry.Record(
                now,
                description.MandantId,
                description.IsAdministrative,
                actor.Kind,
                actor.Id,
                actor.Name,
                description.EntityType,
                description.EntityId,
                description.Label,
                entry.State switch
                {
                    EntityState.Added => AuditAction.Created,
                    EntityState.Deleted => AuditAction.Deleted,
                    _ => AuditAction.Changed,
                },
                description.Changes));
        }
    }

    private sealed record Description(
        string EntityType,
        string EntityId,
        string Label,
        Guid? MandantId,
        bool IsAdministrative,
        IReadOnlyList<AuditChange> Changes);

    /// <summary>The rule for each kind of record. Returns null for a kind nobody has thought about yet.</summary>
    private static Description? Describe(EntityEntry entry, NameLookup names) => entry.Entity switch
    {
        Mandant mandant => new Description(
            "Mandant",
            mandant.Id.ToString(),
            mandant.Name,
            mandant.Id,
            IsAdministrative: true,
            FieldChanges(entry, nameof(Mandant.Name), nameof(Mandant.Type))),

        MandantAccess access => new Description(
            "MandantAccess",
            $"{access.MandantId}/{access.UserId}",
            names.User(access.UserId),
            access.MandantId,
            IsAdministrative: true,
            PresenceChanges(entry, ("User", names.User(access.UserId)), ("Mandant", names.Mandant(access.MandantId)))),

        AppUser user => new Description(
            "User",
            user.Id.ToString(),
            user.DisplayName,
            MandantId: null,
            IsAdministrative: true,
            [
                .. FieldChanges(
                    entry,
                    nameof(AppUser.Email),
                    nameof(AppUser.SecondEmail),
                    nameof(AppUser.DisplayName),
                    nameof(AppUser.IsAdmin),
                    nameof(AppUser.TwoFactorEnabled),
                    nameof(AppUser.LockoutEnd)),
                .. SecretChange(entry, nameof(AppUser.PasswordHash), "Password"),
            ]),

        // The signature counter changes with every sign-in; only adding and removing matters.
        IdentityUserPasskey<Guid> passkey => new Description(
            "UserPasskey",
            Shorten(Base64Url.EncodeToString(passkey.CredentialId), AuditEntry.EntityIdMaxLength),
            passkey.Data.Name ?? string.Empty,
            MandantId: null,
            IsAdministrative: true,
            entry.State == EntityState.Modified ? [] : PresenceChanges(entry, ("User", names.User(passkey.UserId)))),

        // Which key backups are encrypted for decides who can read them: every change is recorded.
        BackupKey key => new Description(
            "BackupKey",
            key.Id.ToString(),
            key.KeyId.Length > 16 ? key.KeyId[..16] : key.KeyId,
            MandantId: null,
            IsAdministrative: true,
            FieldChanges(entry, nameof(BackupKey.KeyId), nameof(BackupKey.RetiredAt))),

        // Never the token or its hash; "last used" changes with every backup and is not a change by a person.
        // A general Unterlage of the Steuerwissen: what it is, for which years, from whom, and whether it is searched. Its
        // preparation for the search is no change by a person.
        Domain.Steuerwissen.Unterlage unterlage => new Description(
            "Unterlage",
            unterlage.Id.ToString(),
            unterlage.Titel,
            MandantId: null,
            IsAdministrative: true,
            FieldChanges(
                entry,
                nameof(Domain.Steuerwissen.Unterlage.Titel),
                nameof(Domain.Steuerwissen.Unterlage.Art),
                nameof(Domain.Steuerwissen.Unterlage.JahrVon),
                nameof(Domain.Steuerwissen.Unterlage.JahrBis),
                nameof(Domain.Steuerwissen.Unterlage.Herausgeber),
                nameof(Domain.Steuerwissen.Unterlage.QuelleAdresse),
                nameof(Domain.Steuerwissen.Unterlage.Stand),
                nameof(Domain.Steuerwissen.Unterlage.Aktiv),
                nameof(Domain.Steuerwissen.Unterlage.ErsetztDurchId),
                nameof(Domain.Steuerwissen.Unterlage.Dateiname))),

        BackupToken token => new Description(
            "BackupToken",
            token.Id.ToString(),
            token.Name,
            MandantId: null,
            IsAdministrative: true,
            FieldChanges(entry, nameof(BackupToken.Name), nameof(BackupToken.RevokedAt))),

        // Which mailbox the application may read, and whether it still can. Never a token (none is stored here); when it
        // last answered and the code of a passing error change with every run and are no change by a person.
        Domain.Postfach.PostfachVerbindung verbindung => new Description(
            "PostfachVerbindung",
            verbindung.Id.ToString(),
            verbindung.Konto,
            MandantId: null,
            IsAdministrative: true,
            FieldChanges(
                entry,
                nameof(Domain.Postfach.PostfachVerbindung.Anbieter),
                nameof(Domain.Postfach.PostfachVerbindung.Konto),
                nameof(Domain.Postfach.PostfachVerbindung.Stand),
                nameof(Domain.Postfach.PostfachVerbindung.VerbundenAm),
                nameof(Domain.Postfach.PostfachVerbindung.GetrenntAm))),

        // Which folder belongs to which Mandant decides where a Beleg lands: an administrator's decision, shown with the
        // Mandant. When it was last read is no change by a person.
        Domain.Postfach.PostfachOrdner ordner => new Description(
            "PostfachOrdner",
            ordner.Id.ToString(),
            ordner.Pfad,
            ordner.MandantId,
            IsAdministrative: true,
            FieldChanges(
                entry,
                nameof(Domain.Postfach.PostfachOrdner.Pfad),
                nameof(Domain.Postfach.PostfachOrdner.AbholenAb),
                nameof(Domain.Postfach.PostfachOrdner.GeloestAm))),

        // A fetched mail is itself a line of a record and never changes, but for being ticked off by a person – that is
        // recorded, by when it was received. Sender and subject stay in the row.
        Domain.Postfach.PostfachNachricht nachricht => new Description(
            "PostfachNachricht",
            nachricht.Id.ToString(),
            $"E-Mail vom {nachricht.EmpfangenAm.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}",
            nachricht.MandantId,
            IsAdministrative: false,
            entry.State == EntityState.Modified ? FieldChanges(entry, nameof(Domain.Postfach.PostfachNachricht.ErledigtAm)) : []),

        // A folder several Mandanten share, and which Mandanten those are: an administrator's decision. When it was last
        // read is no change by a person.
        Domain.Postfach.PostfachSammelordner sammelordner => new Description(
            "PostfachSammelordner",
            sammelordner.Id.ToString(),
            sammelordner.Pfad,
            MandantId: null,
            IsAdministrative: true,
            FieldChanges(
                entry,
                nameof(Domain.Postfach.PostfachSammelordner.Pfad),
                nameof(Domain.Postfach.PostfachSammelordner.AbholenAb),
                nameof(Domain.Postfach.PostfachSammelordner.GeloestAm))),

        Domain.Postfach.PostfachSammelordnerMandant teilnehmer => new Description(
            "PostfachSammelordnerMandant",
            $"{teilnehmer.SammelordnerId}/{teilnehmer.MandantId}",
            names.Mandant(teilnehmer.MandantId),
            teilnehmer.MandantId,
            IsAdministrative: true,
            PresenceChanges(entry, ("Mandant", names.Mandant(teilnehmer.MandantId)))),

        // An attachment of a shared folder that waited for a person: which Mandant the person chose, or that it is no
        // Beleg. That it started to wait is a line of the record of the fetch; sender, subject and file name never
        // reach the log.
        Domain.Postfach.PostfachZuordnung zuordnung => new Description(
            "PostfachZuordnung",
            zuordnung.Id.ToString(),
            $"Anhang einer E-Mail vom {zuordnung.EmpfangenAm.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}",
            zuordnung.MandantId,
            IsAdministrative: false,
            entry.State == EntityState.Modified
                ? FieldChanges(entry, nameof(Domain.Postfach.PostfachZuordnung.Stand), nameof(Domain.Postfach.PostfachZuordnung.MandantId))
                : []),

        _ => null,
    };

    /// <summary>
    /// The rule for all master data: every field is recorded. Where a field points to another
    /// record, the log shows that record's name instead of its ID.
    /// </summary>
    private static async Task<Description> DescribeStammdatenAsync(
        DbContext context,
        EntityEntry entry,
        IStammdaten stammdaten,
        CancellationToken cancellationToken) =>
        new(
            entry.Metadata.ClrType.Name,
            stammdaten.Id.ToString(),
            stammdaten.DisplayLabel,
            stammdaten.MandantId,
            IsAdministrative: false,
            await AllFieldChangesAsync(context, entry, [nameof(IStammdaten.Id), nameof(IStammdaten.MandantId)], cancellationToken));

    /// <summary>
    /// The rule for the books: every field is recorded, amounts and texts included, because the log
    /// is the history of the books. Left out are the keys and the version counter, which only
    /// guards against lost updates. Referenced records appear by name.
    /// </summary>
    private static async Task<Description?> DescribeBuchhaltungAsync(DbContext context, EntityEntry entry, CancellationToken cancellationToken)
    {
        const string Version = nameof(Buchung.Version);
        string[] keys = [nameof(IMandantOwned.MandantId), "Id"];
        return entry.Entity switch
        {
            Buchung buchung => Of(buchung, buchung.Id.ToString(), buchung.DisplayLabel, await AllFieldChangesAsync(context, entry, [.. keys, Version], cancellationToken)),
            BuchungPosition position => Of(
                position,
                $"{position.BuchungId}/{position.Nr.ToString(CultureInfo.InvariantCulture)}",
                $"{(await TrackedOrFindAsync<Buchung>(context, position.BuchungId, cancellationToken))?.DisplayLabel ?? position.BuchungId.ToString()}, {position.DisplayLabel}",
                await AllFieldChangesAsync(context, entry, [.. keys, nameof(BuchungPosition.BuchungId), nameof(BuchungPosition.Nr)], cancellationToken)),
            Beleg beleg => Of(beleg, beleg.Id.ToString(), beleg.DisplayLabel, await AllFieldChangesAsync(context, entry, [.. keys, Version], cancellationToken)),

            // When, by which service, how many pages and which Vorschlag; the prepared result itself is the Vorschlag's business.
            BelegErkennung erkennung => Of(
                erkennung,
                erkennung.Id.ToString(),
                $"Erkennung von {(await TrackedOrFindAsync<Beleg>(context, erkennung.BelegId, cancellationToken))?.DisplayLabel ?? erkennung.BelegId.ToString()}",
                await AllFieldChangesAsync(context, entry, [.. keys, nameof(BelegErkennung.Ergebnis)], cancellationToken)),
            Wirtschaftsgut gut => Of(gut, gut.Id.ToString(), gut.DisplayLabel, await AllFieldChangesAsync(context, entry, [.. keys, Version], cancellationToken)),
            UvaMeldung meldung => Of(meldung, meldung.Id.ToString(), meldung.DisplayLabel, await AllFieldChangesAsync(context, entry, keys, cancellationToken)),
            Fahrt fahrt => Of(fahrt, fahrt.Id.ToString(), fahrt.DisplayLabel, await AllFieldChangesAsync(context, entry, [.. keys, Version], cancellationToken)),
            FahrtenJahresuebernahme uebernahme => Of(uebernahme, uebernahme.Id.ToString(), uebernahme.DisplayLabel, await AllFieldChangesAsync(context, entry, keys, cancellationToken)),

            // The snapshot repeats what the log has recorded field by field already; its result fields are recorded.
            EigenverbrauchJahr jahr => Of(jahr, jahr.Id.ToString(), await EigenverbrauchLabelAsync(context, jahr, cancellationToken), await AllFieldChangesAsync(context, entry, [.. keys, Version, nameof(EigenverbrauchJahr.Snapshot)], cancellationToken)),
            EigenverbrauchQuelle quelle => Of(
                quelle,
                quelle.Id.ToString(),
                $"{await EigenverbrauchLabelAsync(context, await TrackedOrFindAsync<EigenverbrauchJahr>(context, quelle.EigenverbrauchJahrId, cancellationToken), cancellationToken)}, {quelle.DisplayLabel}",
                await AllFieldChangesAsync(context, entry, [.. keys, nameof(EigenverbrauchQuelle.EigenverbrauchJahrId)], cancellationToken)),
            EigenverbrauchRechnungszeile zeile => Of(
                zeile,
                zeile.Id.ToString(),
                $"{await EigenverbrauchLabelAsync(context, await TrackedOrFindAsync<EigenverbrauchJahr>(context, zeile.EigenverbrauchJahrId, cancellationToken), cancellationToken)}, {zeile.DisplayLabel}",
                await AllFieldChangesAsync(context, entry, [.. keys, nameof(EigenverbrauchRechnungszeile.EigenverbrauchJahrId)], cancellationToken)),

            // The takeover: who handed in which file, the workbook totals, and each row with the Vorschlag it became.
            Uebernahme uebernahme => Of(uebernahme, uebernahme.Id.ToString(), uebernahme.DisplayLabel, await AllFieldChangesAsync(context, entry, keys, cancellationToken)),
            UebernahmeKontrollsumme summe => Of(summe, summe.Id.ToString(), summe.DisplayLabel, await AllFieldChangesAsync(context, entry, [.. keys, nameof(UebernahmeKontrollsumme.UebernahmeId)], cancellationToken)),
            UebernahmeZeile zeile => Of(zeile, zeile.Id.ToString(), zeile.DisplayLabel, await AllFieldChangesAsync(context, entry, [.. keys, nameof(UebernahmeZeile.UebernahmeId), nameof(UebernahmeZeile.ErsetztDurchUebernahmeId)], cancellationToken)),

            // Invoices and their lines, like a Buchung: every field, the recipient and the amounts included.
            Rechnung rechnung => Of(rechnung, rechnung.Id.ToString(), rechnung.DisplayLabel, await AllFieldChangesAsync(context, entry, [.. keys, Version], cancellationToken)),
            RechnungPosition position => Of(
                position,
                $"{position.RechnungId}/{position.Nr.ToString(CultureInfo.InvariantCulture)}",
                $"{(await TrackedOrFindAsync<Rechnung>(context, position.RechnungId, cancellationToken))?.DisplayLabel ?? position.RechnungId.ToString()}, {position.DisplayLabel}",
                await AllFieldChangesAsync(context, entry, [.. keys, nameof(RechnungPosition.RechnungId), nameof(RechnungPosition.Nr)], cancellationToken)),

            // The end customer is recorded like every field of the books: the change log is the history of the case.
            Vermittlungsfall fall => Of(fall, fall.Id.ToString(), fall.DisplayLabel, await AllFieldChangesAsync(context, entry, [.. keys, Version], cancellationToken)),

            // The closing of a year: who, when, the note and how many Buchungen were festgeschrieben with it.
            Domain.Jahresabschluss.AbgeschlossenesJahr abschluss => Of(abschluss, abschluss.Id.ToString(), abschluss.DisplayLabel, await AllFieldChangesAsync(context, entry, keys, cancellationToken)),

            // The Assistent: title and archive of a thread (its run marks change with every question and are no change by a
            // person); who asked or answered when and with how many tokens – the text stays in the message, which is never
            // changed, as the result of a recognition stays in its row; what a card proposes and who took it over or discarded it.
            AssistentThread thread => Of(
                thread,
                thread.Id.ToString(),
                thread.DisplayLabel,
                await AllFieldChangesAsync(context, entry, [.. keys, nameof(AssistentThread.Version), nameof(AssistentThread.ZuletztAktivAm), nameof(AssistentThread.LaeuftSeit), nameof(AssistentThread.LaeuftFuer), nameof(AssistentThread.LaufSchritt)], cancellationToken)),
            AssistentNachricht nachricht => Of(
                nachricht,
                nachricht.Id.ToString(),
                $"{nachricht.DisplayLabel}, {(await TrackedOrFindAsync<AssistentThread>(context, nachricht.ThreadId, cancellationToken))?.DisplayLabel ?? nachricht.ThreadId.ToString()}",
                await AllFieldChangesAsync(context, entry, [.. keys, nameof(AssistentNachricht.ThreadId), nameof(AssistentNachricht.Text), nameof(AssistentNachricht.Verweise), nameof(AssistentNachricht.Schritte)], cancellationToken)),
            // A Unterlage or note of the Mandant like a general one: its data, not its preparation for the search.
            Domain.Steuerwissen.MandantUnterlage unterlage => Of(
                unterlage,
                unterlage.Id.ToString(),
                unterlage.DisplayLabel,
                await AllFieldChangesAsync(context, entry, [.. keys, Version, nameof(Domain.Steuerwissen.MandantUnterlage.Vorbereitung), nameof(Domain.Steuerwissen.MandantUnterlage.Eingebettet), nameof(Domain.Steuerwissen.MandantUnterlage.VorbereitetAm), nameof(Domain.Steuerwissen.MandantUnterlage.Datei), nameof(Domain.Steuerwissen.MandantUnterlage.Texterkennung), nameof(Domain.Steuerwissen.MandantUnterlage.TexterkennungProblem)], cancellationToken)),
            AssistentKarte karte => Of(
                karte,
                karte.Id.ToString(),
                karte.DisplayLabel,
                await AllFieldChangesAsync(context, entry, [.. keys, nameof(AssistentKarte.Version), nameof(AssistentKarte.ThreadId), nameof(AssistentKarte.NachrichtId), nameof(AssistentKarte.Daten)], cancellationToken)),
            // Bank statements like the books: every field of a line, its text and amount included, and of each step on it;
            // the fingerprint is a technical key.
            Bankimport import => Of(import, import.Id.ToString(), import.DisplayLabel, await AllFieldChangesAsync(context, entry, keys, cancellationToken)),
            Bankbewegung bewegung => Of(bewegung, bewegung.Id.ToString(), bewegung.DisplayLabel, await AllFieldChangesAsync(context, entry, [.. keys, Version, nameof(Bankbewegung.Fingerabdruck)], cancellationToken)),
            Bankzuordnung zuordnung => Of(
                zuordnung,
                zuordnung.Id.ToString(),
                $"{(await TrackedOrFindAsync<Bankbewegung>(context, zuordnung.BankbewegungId, cancellationToken))?.DisplayLabel ?? zuordnung.BankbewegungId.ToString()}, {(await TrackedOrFindAsync<Buchung>(context, zuordnung.BuchungId, cancellationToken))?.DisplayLabel ?? zuordnung.BuchungId.ToString()}",
                await AllFieldChangesAsync(context, entry, keys, cancellationToken)),
            Bankregel regel => Of(regel, regel.Id.ToString(), regel.DisplayLabel, await AllFieldChangesAsync(context, entry, [.. keys, Version], cancellationToken)),

            // „Ist nicht doppelt“ for two Buchungen, by their labels: who decided and when; taking it back deletes it.
            NichtDoppelt nichtDoppelt => Of(
                nichtDoppelt,
                nichtDoppelt.Id.ToString(),
                $"{nichtDoppelt.DisplayLabel}: {(await TrackedOrFindAsync<Buchung>(context, nichtDoppelt.BuchungId, cancellationToken))?.DisplayLabel ?? nichtDoppelt.BuchungId.ToString()}, {(await TrackedOrFindAsync<Buchung>(context, nichtDoppelt.AndereBuchungId, cancellationToken))?.DisplayLabel ?? nichtDoppelt.AndereBuchungId.ToString()}",
                await AllFieldChangesAsync(context, entry, keys, cancellationToken)),

            // A decision „bewusst so“ on a Prüfhinweis: its key, rule, reason, who and when; taking it back deletes it.
            Domain.Pruefung.Pruefentscheidung entscheidung => Of(entscheidung, entscheidung.Id.ToString(), entscheidung.DisplayLabel, await AllFieldChangesAsync(context, entry, [.. keys, Version], cancellationToken)),

            // A review by the language model a person asked for: scope, when, who, how many Buchungen and conjectures. The
            // conjectures themselves (the model's words) stay in the row, as the text of an answer stays in its message.
            Domain.Pruefung.PruefDurchsicht durchsicht => Of(durchsicht, durchsicht.Id.ToString(), durchsicht.DisplayLabel, await AllFieldChangesAsync(context, entry, [.. keys, Version, nameof(Domain.Pruefung.PruefDurchsicht.Ergebnis), nameof(Domain.Pruefung.PruefDurchsicht.DatenStand)], cancellationToken)),

            // A Lohnzettel like the books: every Kennzahl and day, the paying office, the note, and its Beleg by name.
            Domain.Veranlagung.Lohnzettel lohnzettel => Of(lohnzettel, lohnzettel.Id.ToString(), lohnzettel.DisplayLabel, await AllFieldChangesAsync(context, entry, [.. keys, Version], cancellationToken)),

            // The settings of a year: the carry-forward entered, the agreement on Telearbeit, the note.
            Domain.Veranlagung.VeranlagungJahr einstellungen => Of(einstellungen, einstellungen.Id.ToString(), einstellungen.DisplayLabel, await AllFieldChangesAsync(context, entry, [.. keys, Version], cancellationToken)),

            // An Einreichung like a UVA report: the day, who, every figure of the snapshot, and the taking back with its reason.
            Domain.Veranlagung.VeranlagungEinreichung einreichung => Of(einreichung, einreichung.Id.ToString(), einreichung.DisplayLabel, await AllFieldChangesAsync(context, entry, keys, cancellationToken)),
            _ => null,
        };

        Description Of(IBuchhaltungsdaten record, string id, string label, List<AuditChange> changes) =>
            new(entry.Metadata.ClrType.Name, id, label, record.MandantId, IsAdministrative: false, changes);
    }

    /// <summary>
    /// What is reported stays as it is (AGENTS.md, "Gemeldetes bleibt stehen"): no save changes or deletes a UVA report – its
    /// snapshot is the record of what was reported; a correction is a Berichtigung of its own. A reported Buchung is no part
    /// of that record and stays changeable until its year is closed (docs/AENDERN-STATT-STORNO.md); a festgeschriebene Buchung
    /// and its Positionen are never changed or deleted. The Buchung refuses such changes itself; this holds also for code
    /// that goes around it. The closed year as such is guarded by <see cref="AbgeschlossenBleibtStehen"/>.
    /// </summary>
    private static async Task EnsureReportedStaysAsync(DbContext context, List<EntityEntry> changed, CancellationToken cancellationToken)
    {
        foreach (var entry in changed)
        {
            switch (entry.Entity)
            {
                case UvaMeldung when entry.State != EntityState.Added:
                    throw new InvalidOperationException("A reported UVA is never changed or deleted; a correction is a Berichtigung of its own.");

                // An Einreichung is taken back once, with a reason; nothing else of it ever changes, and it is never deleted.
                case Domain.Veranlagung.VeranlagungEinreichung when entry.State != EntityState.Added
                    && !(entry.State == EntityState.Modified
                        && entry.Property(nameof(Domain.Veranlagung.VeranlagungEinreichung.ZurueckgenommenAm)).OriginalValue is null
                        && entry.Properties.Where(property => property.IsModified).All(property => property.Metadata.Name
                            is nameof(Domain.Veranlagung.VeranlagungEinreichung.ZurueckgenommenAm)
                            or nameof(Domain.Veranlagung.VeranlagungEinreichung.ZurueckgenommenVon)
                            or nameof(Domain.Veranlagung.VeranlagungEinreichung.ZuruecknahmeGrund))):
                    throw new InvalidOperationException("A submitted Veranlagung is never changed or deleted; it is only taken back once, and a correction is an Einreichung of its own.");

                case Buchung when entry.State != EntityState.Added && IsLocked(OriginalStatus(entry)):
                    throw new InvalidOperationException("A festgeschriebene Buchung is never changed or deleted; a correction is a Storno or a Buchung in an open year.");

                case BuchungPosition position:
                    var parent = context.ChangeTracker.Entries<Buchung>().FirstOrDefault(candidate => candidate.Entity.Id == position.BuchungId);
                    var status = parent is not null
                        ? OriginalStatus(parent)
                        : await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
                            .Where(buchung => buchung.Id == position.BuchungId)
                            .Select(buchung => (BuchungStatus?)buchung.Status)
                            .FirstOrDefaultAsync(cancellationToken);
                    if (IsLocked(status))
                    {
                        throw new InvalidOperationException("The Positionen of a festgeschriebene Buchung are never changed; a correction is a Storno or a Buchung in an open year.");
                    }

                    break;
            }
        }

        static BuchungStatus? OriginalStatus(EntityEntry entry) =>
            entry.State == EntityState.Added ? null : (BuchungStatus)entry.Property(nameof(Buchung.Status)).OriginalValue!;

        static bool IsLocked(BuchungStatus? status) => status == BuchungStatus.Festgeschrieben;
    }

    /// <summary>„Eigenverbrauch 2026, Wohnhaus“: the year with the name of its site.</summary>
    private static async Task<string> EigenverbrauchLabelAsync(DbContext context, EigenverbrauchJahr? jahr, CancellationToken cancellationToken)
    {
        if (jahr is null)
        {
            return "Eigenverbrauch";
        }

        var standort = await TrackedOrFindAsync<Standort>(context, jahr.StandortId, cancellationToken);
        return standort is null ? jahr.DisplayLabel : $"{jahr.DisplayLabel}, {standort.DisplayLabel}";
    }

    private static async Task<TEntity?> TrackedOrFindAsync<TEntity>(DbContext context, Guid id, CancellationToken cancellationToken)
        where TEntity : class
    {
        var tracked = context.ChangeTracker.Entries<TEntity>().FirstOrDefault(entry => Equals(entry.Property("Id").CurrentValue, id));
        return tracked?.Entity ?? await context.FindAsync<TEntity>([id], cancellationToken);
    }

    /// <summary>Before and after of every field but <paramref name="skipped"/>, as far as they changed.</summary>
    private static async Task<List<AuditChange>> AllFieldChangesAsync(
        DbContext context,
        EntityEntry entry,
        string[] skipped,
        CancellationToken cancellationToken)
    {
        var changes = new List<AuditChange>();
        foreach (var property in entry.Properties)
        {
            var name = property.Metadata.Name;
            if (skipped.Contains(name))
            {
                continue;
            }

            var isAdded = entry.State == EntityState.Added;
            var isDeleted = entry.State == EntityState.Deleted;
            if (isAdded && property.CurrentValue is null or false)
            {
                continue;
            }

            var before = isAdded ? null : Format(property.OriginalValue);
            var after = isDeleted ? null : Format(property.CurrentValue);
            if (before == after)
            {
                continue;
            }

            if (property.Metadata.IsForeignKey())
            {
                var target = property.Metadata.GetContainingForeignKeys().First().PrincipalEntityType.ClrType;
                before = isAdded ? null : await LabelAsync(context, target, property.OriginalValue, cancellationToken);
                after = isDeleted ? null : await LabelAsync(context, target, property.CurrentValue, cancellationToken);
                name = name.EndsWith("Id", StringComparison.Ordinal) ? name[..^2] : name;
            }

            changes.Add(new AuditChange(name, before, after));
        }

        return changes;
    }

    private static async Task<string?> LabelAsync(DbContext context, Type entityType, object? key, CancellationToken cancellationToken)
    {
        if (key is null)
        {
            return null;
        }

        var found = await context.FindAsync(entityType, [key], cancellationToken);
        return found switch
        {
            IStammdaten stammdaten => stammdaten.DisplayLabel,
            IBuchhaltungsdaten record => record.DisplayLabel,
            _ => Format(key),
        };
    }

    /// <summary>Before and after of the named fields, as far as they changed.</summary>
    private static List<AuditChange> FieldChanges(EntityEntry entry, params string[] fields)
    {
        var changes = new List<AuditChange>();
        foreach (var field in fields)
        {
            var property = entry.Property(field);
            var before = entry.State == EntityState.Added ? null : Format(property.OriginalValue);
            var after = entry.State == EntityState.Deleted ? null : Format(property.CurrentValue);

            // A new record lists what it starts with; "no" and "empty" are not worth a line.
            if (entry.State == EntityState.Added && property.CurrentValue is null or false)
            {
                continue;
            }

            if (before != after)
            {
                changes.Add(new AuditChange(field, before, after));
            }
        }

        return changes;
    }

    /// <summary>Records that a secret changed, never its value.</summary>
    private static List<AuditChange> SecretChange(EntityEntry entry, string field, string name)
    {
        var property = entry.Property(field);
        var changed = entry.State switch
        {
            EntityState.Added => property.CurrentValue is not null,
            EntityState.Modified => !Equals(property.OriginalValue, property.CurrentValue),
            _ => false,
        };
        return changed ? [new AuditChange(name, null, null)] : [];
    }

    /// <summary>For records that only exist or not: the given facts appear or disappear.</summary>
    private static List<AuditChange> PresenceChanges(EntityEntry entry, params (string Field, string Value)[] facts) =>
        entry.State switch
        {
            EntityState.Added => [.. facts.Select(fact => new AuditChange(fact.Field, null, fact.Value))],
            EntityState.Deleted => [.. facts.Select(fact => new AuditChange(fact.Field, fact.Value, null))],
            _ => [],
        };

    private static string? Format(object? value) => value switch
    {
        null => null,
        string text => Shorten(text, ValueMaxLength),
        bool flag => flag ? "true" : "false",
        DateTimeOffset moment => moment.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
        Enum member => member.ToString(),
        DateOnly day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),

        // The same amount reads the same whether it comes from the database (100.00) or from code (100).
        decimal number => number.ToString("0.00##########", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        System.Collections.IEnumerable list => Shorten(string.Join("; ", list.Cast<object>()), ValueMaxLength) is { Length: > 0 } joined ? joined : null,
        _ => Shorten(value.ToString() ?? string.Empty, ValueMaxLength),
    };

    private static string Shorten(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    /// <summary>Names of the users and Mandanten that entries refer to, as they are at the time of the change.</summary>
    private sealed class NameLookup(Dictionary<Guid, string> users, Dictionary<Guid, string> mandanten)
    {
        public string User(Guid id) => users.GetValueOrDefault(id, id.ToString());

        public string Mandant(Guid id) => mandanten.GetValueOrDefault(id, id.ToString());

        public static async Task<NameLookup> LoadAsync(DbContext context, List<EntityEntry> changed, CancellationToken cancellationToken)
        {
            var userIds = new HashSet<Guid>();
            var mandantIds = new HashSet<Guid>();
            foreach (var entry in changed)
            {
                switch (entry.Entity)
                {
                    case Domain.Postfach.PostfachSammelordnerMandant teilnehmer:
                        mandantIds.Add(teilnehmer.MandantId);
                        break;
                    case MandantAccess access:
                        userIds.Add(access.UserId);
                        mandantIds.Add(access.MandantId);
                        break;
                    case IdentityUserPasskey<Guid> passkey when entry.State != EntityState.Modified:
                        userIds.Add(passkey.UserId);
                        break;
                }
            }

            // What is being saved right now wins over what the database still says.
            var users = context.ChangeTracker.Entries<AppUser>()
                .Where(entry => userIds.Contains(entry.Entity.Id))
                .ToDictionary(entry => entry.Entity.Id, entry => entry.Entity.DisplayName);
            var mandanten = context.ChangeTracker.Entries<Mandant>()
                .Where(entry => mandantIds.Contains(entry.Entity.Id))
                .ToDictionary(entry => entry.Entity.Id, entry => entry.Entity.Name);

            var missingUsers = userIds.Where(id => !users.ContainsKey(id)).ToList();
            if (missingUsers.Count > 0)
            {
                var loaded = await context.Set<AppUser>().AsNoTracking()
                    .Where(user => missingUsers.Contains(user.Id))
                    .Select(user => new { user.Id, user.DisplayName })
                    .ToListAsync(cancellationToken);
                loaded.ForEach(user => users[user.Id] = user.DisplayName);
            }

            var missingMandanten = mandantIds.Where(id => !mandanten.ContainsKey(id)).ToList();
            if (missingMandanten.Count > 0)
            {
                var loaded = await context.Set<Mandant>().AsNoTracking()
                    .Where(mandant => missingMandanten.Contains(mandant.Id))
                    .Select(mandant => new { mandant.Id, mandant.Name })
                    .ToListAsync(cancellationToken);
                loaded.ForEach(mandant => mandanten[mandant.Id] = mandant.Name);
            }

            return new NameLookup(users, mandanten);
        }
    }
}

/// <summary>Used where nobody is signed in: start-up tasks and requests without a session.</summary>
internal sealed class SystemActorProvider : IActorProvider
{
    public Actor Current => Actor.System;
}
