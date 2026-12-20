import { useQueryClient } from '@tanstack/react-query'
import { bankzeileQuery, useZuordnen, useZuruecknehmen, type Bankbewegung } from '../../../api/bank.ts'
import { useLinkBeleg, useUnlinkBeleg } from '../../../api/belege.ts'
import { buchungenKeys, type GeschaeftsfallTreffer } from '../../../api/buchungen.ts'
import { ApiError } from '../../../api/client.ts'
import { errorText } from '../../../api/queries.ts'
import { useRejectVorschlaege, useRestoreVorschlaege, zurWiederherstellung, type VorschlagView } from '../../../api/vorschlaege.ts'
import { formatDate, formatEuro } from '../../../ui/format.ts'
import { betragSatz, type NeuEingegeben } from '../../buchung/SchonGebucht.tsx'
import { bruttoVon, herkuenfte } from './vorgang.ts'

// „Gehört zusammen“ for a Vorschlag of the Eingang whose confirmation stopped because the business case seems booked
// already (docs/DOPPELTE.md). The Vorschlag must not become a second Buchung: it is rejected, and what it brought along goes
// to the existing Buchung – its Beleg (the Belegerkennung) is laid to it, its bank line (a Vorschlag from the bank page) is
// assigned to it. Two steps with the existing calls: rejecting first, then carrying over. Should the second fail, the
// Vorschlag stays rejected and what it brought waits where it always waits – the Beleg in the Belegprüfung, the line
// ungeklärt on the bank page –, and the sentence says where to finish.

/** What is being confirmed, as the decision shows it: the Vorschlag, with the correction where one goes along. */
export function neuAusVorschlag(vorschlag: VorschlagView, eingabe?: { belegnummer: string; belegdatum: string; positionen: readonly { brutto: number }[] }): NeuEingegeben {
  const buchung = vorschlag.buchung
  return {
    partnerName: buchung.partnerName,
    belegnummer: eingabe?.belegnummer ?? buchung.belegnummer,
    belegdatum: eingabe?.belegdatum ?? buchung.belegdatum,
    brutto: bruttoVon(eingabe?.positionen ?? buchung.positionen),
    zahlungsdatum: buchung.zahlungsdatum,
    hatBeleg: buchung.belegIds.length > 0,
    hatBankzeile: buchung.bankzeilen.length > 0,
    herkunft: `Vorschlag ${herkuenfte[buchung.herkunft].label}`,
  }
}

/** The day of payment that will count once the line is assigned, said in a sentence; empty when nothing changes. */
function zahlungstagSatz(treffer: GeschaeftsfallTreffer, tag: string): string {
  const bisher = treffer.buchung.zahlungsdatum
  if (bisher === null) return ` Sie gilt dann als bezahlt am ${formatDate(tag)} laut Bank.`
  if (bisher === tag) return ''
  return ` Als Zahlungstag gilt dann der ${formatDate(tag)} laut Bank statt des ${formatDate(bisher)}, solange sich der Tag noch ändern lässt.`
}

/** What „Gehört zusammen“ does with this Vorschlag and that Buchung, in words. */
export function zusammenSatz(vorschlag: VorschlagView, treffer: GeschaeftsfallTreffer, neu: NeuEingegeben): string {
  const buchung = vorschlag.buchung
  const zeile = buchung.bankzeilen[0]
  const name = `${treffer.buchung.belegnummer} von ${treffer.buchung.partnerName}`
  if (treffer.buchung.status === 'Vorschlag') {
    // Two Vorschläge of one step: the other is no Buchung yet, so nothing can be carried over to it.
    const reste = [
      buchung.belegIds.length > 0 ? 'sein Beleg wartet dann in der Belegprüfung' : null,
      zeile ? 'seine Bankzeile ist wieder ungeklärt' : null,
    ].filter(Boolean)
    return `Der andere (${name}) ist selbst noch ein Vorschlag. Dieser hier wird abgelehnt${reste.length > 0 ? `; ${reste.join(', ')} – zuzuordnen, sobald der andere bestätigt ist` : ''}.`
  }
  const teile = [
    buchung.belegIds.length > 0 ? `sein Beleg kommt zur Buchung ${name}` : null,
    zeile ? `seine Bankzeile vom ${formatDate(zeile.buchungsdatum)} über ${formatEuro(zeile.betrag)} wird der Buchung ${name} zugeordnet` : null,
  ].filter(Boolean)
  return (
    `Der Vorschlag wird abgelehnt${teile.length > 0 ? `; ${teile.join(', ')}` : `; die Buchung ${name} bleibt, wie sie ist`}. Es entsteht keine zweite Buchung.` +
    (zeile ? zahlungstagSatz(treffer, zeile.buchungsdatum) : '') +
    betragSatz(treffer, neu)
  )
}

/** Where the remaining step is done when carrying over failed. */
export type RestZiel = { art: 'bank'; kontoId: string } | { art: 'beleg'; belegId: string }

/** What „Gehört zusammen“ did: the rejected Vorschlag, the Belege laid and lines assigned, and a sentence if a step failed. */
export interface Zusammengelegt {
  abgelehnt: VorschlagView
  belegIds: string[]
  zeilen: Bankbewegung[]
  /** The second step failed: what happened and where to finish. */
  rest: { text: string; ziel: RestZiel } | null
}

/** Rejects the Vorschlag and carries its Beleg and its bank line over to the existing Buchung; undo takes both back. */
export function useVorschlagZusammenlegen(mandantId: string) {
  const queryClient = useQueryClient()
  const reject = useRejectVorschlaege(mandantId)
  const restore = useRestoreVorschlaege(mandantId)
  const link = useLinkBeleg(mandantId)
  const unlink = useUnlinkBeleg(mandantId)
  const zuordnen = useZuordnen(mandantId)
  const zuruecknehmen = useZuruecknehmen(mandantId)

  /** Rejects first: a refusal there changes nothing and is thrown. A refusal of the second step is said in `rest`. */
  async function ausfuehren(vorschlag: VorschlagView, treffer: GeschaeftsfallTreffer): Promise<Zusammengelegt> {
    const buchung = vorschlag.buchung
    const [abgelehnt] = await reject.mutateAsync([{ id: buchung.id, version: buchung.version }])
    const ergebnis: Zusammengelegt = { abgelehnt: abgelehnt ?? vorschlag, belegIds: [], zeilen: [], rest: null }
    if (treffer.buchung.status === 'Vorschlag') return ergebnis

    const name = `${treffer.buchung.belegnummer} von ${treffer.buchung.partnerName}`
    for (const belegId of buchung.belegIds) {
      try {
        await link.mutateAsync({ belegId, buchungId: treffer.buchung.id })
        ergebnis.belegIds.push(belegId)
      } catch (error) {
        ergebnis.rest ??= {
          text: `Der Vorschlag ist abgelehnt, aber der Beleg ließ sich nicht zur Buchung ${name} legen: ${errorText(error)} Er wartet in der Belegprüfung; dort lässt er sich mit „Zu bestehender Buchung legen“ zuordnen.`,
          ziel: { art: 'beleg', belegId },
        }
      }
    }
    for (const zeile of buchung.bankzeilen) {
      try {
        // The line as it stands now: rejecting the Vorschlag made it ungeklärt again.
        const frisch = await queryClient.fetchQuery({ ...bankzeileQuery(mandantId, zeile.id), staleTime: 0 })
        const [zugeordnet] = await zuordnen.mutateAsync([
          {
            bewegungId: zeile.id,
            version: frisch.version,
            posten: [{ buchungId: treffer.buchung.id, betrag: null }],
            // The bank's day counts, as long as the Buchung's day may still change; otherwise the server keeps it.
            zahlungsdatumUebernehmen: true,
            merken: false,
          },
        ])
        if (zugeordnet) ergebnis.zeilen.push(zugeordnet)
      } catch (error) {
        ergebnis.rest ??= {
          text: `Der Vorschlag ist abgelehnt, aber die Bankzeile vom ${formatDate(zeile.buchungsdatum)} ließ sich der Buchung ${name} nicht zuordnen: ${errorText(error)} Sie ist wieder ungeklärt; auf der Seite „Bank“ lässt sie sich zuordnen.`,
          ziel: { art: 'bank', kontoId: zeile.bankkontoId },
        }
      }
    }
    await queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) })
    return ergebnis
  }

  /**
   * Takes it back: the Belege off the Buchung, the lines' assignment back. With only Belege carried over the Vorschlag comes
   * back with them; a Vorschlag from a bank line stays rejected – its line is ungeklärt again and is cleared on the bank page.
   * Says what it did.
   */
  async function rueckgaengig(ergebnis: Zusammengelegt): Promise<string> {
    for (const belegId of ergebnis.belegIds) await unlink.mutateAsync(belegId)
    for (const zeile of ergebnis.zeilen) await zuruecknehmen.mutateAsync({ id: zeile.id, version: zeile.version })
    await queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) })
    if (ergebnis.zeilen.length > 0 || ergebnis.abgelehnt.buchung.bankzeilen.length > 0) {
      return 'Rückgängig gemacht – die Bankzeile ist wieder ungeklärt; auf der Seite „Bank“ lässt sie sich neu klären.'
    }
    await restore.mutateAsync([zurWiederherstellung(ergebnis.abgelehnt)])
    return 'Rückgängig gemacht – der Vorschlag wartet wieder.'
  }

  return { ausfuehren, rueckgaengig }
}

/** The short sentence of the toast after „Gehört zusammen“. */
export function zusammenMeldung(titel: string, treffer: GeschaeftsfallTreffer, ergebnis: Zusammengelegt): string {
  const name = `${treffer.buchung.belegnummer} von ${treffer.buchung.partnerName}`
  if (treffer.buchung.status === 'Vorschlag') return `„${titel}“ ist abgelehnt.`
  const teile = [ergebnis.belegIds.length > 0 ? 'Beleg' : null, ergebnis.zeilen.length > 0 ? 'Bankzeile' : null].filter(Boolean)
  return teile.length > 0 ? `„${titel}“ abgelehnt; ${teile.join(' und ')} bei Buchung ${name}.` : `„${titel}“ abgelehnt; Buchung ${name} bleibt.`
}

/** A stop of the server when confirming: the Vorschlag it is about and the Buchungen found. Null for any other refusal. */
export function stopBeimBestaetigen(error: unknown, ids: readonly string[]): { vorschlagId: string; treffer: GeschaeftsfallTreffer[] } | null {
  if (!(error instanceof ApiError) || error.status !== 409) return null
  const treffer = Array.isArray(error.extensions.doppelte) ? (error.extensions.doppelte as GeschaeftsfallTreffer[]) : []
  if (treffer.length === 0) return null
  // With several refused the answer carries the Buchungen of the first one named.
  const genannt = Object.keys(error.fieldErrors).find((key) => key.startsWith('vorschlaege.'))?.slice('vorschlaege.'.length)
  const vorschlagId = genannt ?? (ids.length === 1 ? ids[0] : undefined)
  return vorschlagId ? { vorschlagId, treffer } : null
}
