import { queryOptions, useMutation, useQueryClient } from '@tanstack/react-query'
import { belegeKeys, type DuplicateHint } from './belege.ts'
import { buchungenKeys, type BuchungEingabe, type BuchungView } from './buchungen.ts'
import { ApiError, api } from './client.ts'
import { einnahmenAusgabenKeys } from './einnahmenAusgaben.ts'
import { stammdatenKey } from './stammdaten.ts'
import { uvaKeys } from './uva.ts'

// The Eingang of a Mandant as the server keeps it: Vorschläge an import prepared, which count nowhere
// until a person confirms them. Confirming checks each exactly like a Buchung entered by hand; every
// step on several is all-or-nothing. Undo: a confirmation is taken back (`unconfirm`), a rejection
// undone by handing the rejected Vorschlag back (`restore`) – both shortly after, by the same person.

/**
 * A Vorschlag as the Eingang shows it: the Buchung as prepared (with names, Belege, Stichtag and
 * whether its period is reported), the label of the import it came with, when it came in, the
 * Voranmeldungszeitraum it would fall into, existing Buchungen that may be the same document, and the
 * sentences confirming it unchanged would be refused with.
 */
export interface VorschlagView {
  buchung: BuchungView
  /** The label of the import, „Übernahme Geschäftsjahr 2026“. */
  bezeichnung: string | null
  eingegangenAm: string
  /** „4. Quartal 2026“; null while unpaid (Istbesteuerung) or in a year without UVA. */
  zeitraum: string | null
  dubletten: DuplicateHint[]
  regelverstoesse: string[]
  /**
   * What the import asks to look at before confirming, one sentence each – for example the note of
   * the workbook row it came from. Only shown; it does not stop confirming.
   */
  hinweise: string[]
}

/** A Vorschlag or Buchung with the version that was read. */
export interface VorschlagVersion {
  id: string
  version: number
}

/** Confirming one Vorschlag: as proposed, or with the person's changes in `buchung`. */
export interface VorschlagBestaetigung extends VorschlagVersion {
  buchung?: BuchungEingabe
  /** Books it although a Buchung with the same partner and Belegnummer exists. */
  trotzdemSpeichern?: boolean
}

/** A rejected Vorschlag handed back to undo the rejection. Origin and label come from the server's change log. */
export interface VorschlagWiederherstellung {
  id: string
  buchung: BuchungEingabe
  belegIds: string[]
}

const base = (mandantId: string) => `/mandanten/${mandantId}/vorschlaege`

export const vorschlaegeKeys = {
  all: (mandantId: string) => ['mandanten', mandantId, 'vorschlaege'] as const,
  list: (mandantId: string) => [...vorschlaegeKeys.all(mandantId), 'list'] as const,
  vorschlag: (mandantId: string, id: string) => [...vorschlaegeKeys.all(mandantId), 'vorschlag', id] as const,
}

/** The open Vorschläge of the Mandant, oldest arrival first. */
export const vorschlaegeQuery = (mandantId: string) =>
  queryOptions({
    queryKey: vorschlaegeKeys.list(mandantId),
    queryFn: ({ signal }) => api<VorschlagView[]>(base(mandantId), { signal }),
  })

/** One open Vorschlag; 404 once it is confirmed or rejected. */
export const vorschlagQuery = (mandantId: string, id: string) =>
  queryOptions({
    queryKey: vorschlaegeKeys.vorschlag(mandantId, id),
    queryFn: ({ signal }) => api<VorschlagView>(`${base(mandantId)}/${id}`, { signal }),
  })

export const confirmVorschlaege = (mandantId: string, vorschlaege: VorschlagBestaetigung[]) =>
  api<BuchungView[]>(`${base(mandantId)}/confirm`, { body: { vorschlaege } })

export const rejectVorschlaege = (mandantId: string, vorschlaege: VorschlagVersion[]) =>
  api<VorschlagView[]>(`${base(mandantId)}/reject`, { body: { vorschlaege } })

export const unconfirmVorschlaege = (mandantId: string, buchungen: VorschlagVersion[]) =>
  api<VorschlagView[]>(`${base(mandantId)}/unconfirm`, { body: { vorschlaege: buchungen } })

export const restoreVorschlaege = (mandantId: string, vorschlaege: VorschlagWiederherstellung[]) =>
  api<VorschlagView[]>(`${base(mandantId)}/restore`, { body: { vorschlaege } })

/** What to hand back to undo a rejection: the Vorschlag as the rejection answered with it. */
export function zurWiederherstellung(view: VorschlagView): VorschlagWiederherstellung {
  const buchung = view.buchung
  return {
    id: buchung.id,
    belegIds: buchung.belegIds,
    buchung: {
      art: buchung.art,
      geschaeftspartnerId: buchung.geschaeftspartnerId,
      belegnummer: buchung.belegnummer,
      belegdatum: buchung.belegdatum,
      leistungsdatum: buchung.leistungsdatum ?? undefined,
      zahlungsdatum: buchung.zahlungsdatum ?? undefined,
      zahlungsweg: buchung.zahlungsweg,
      technischeAnlageId: buchung.technischeAnlageId ?? undefined,
      begruendung: buchung.begruendung ?? undefined,
      positionen: buchung.positionen.map((position) => ({
        bezeichnung: position.bezeichnung ?? undefined,
        kategorieId: position.kategorieId,
        steuerschluessel: position.steuerschluessel,
        netto: position.netto,
        umsatzsteuer: position.umsatzsteuer,
        brutto: position.brutto,
        privatanteilProzent: position.privatanteilProzent ?? undefined,
      })),
    },
  }
}

const vorschlagPrefix = 'vorschlaege.'

/** The Vorschläge a refusal names: with several asked, every one that stopped the step. */
export function abgelehnteVorschlaege(error: unknown): string[] {
  if (!(error instanceof ApiError)) return []
  return Object.keys(error.fieldErrors)
    .filter((key) => key.startsWith(vorschlagPrefix))
    .map((key) => key.slice(vorschlagPrefix.length))
}

/** The sentence a refusal says about one Vorschlag. */
export function satzZu(error: unknown, id: string): string | undefined {
  return error instanceof ApiError ? error.fieldErrors[`${vorschlagPrefix}${id}`]?.[0] : undefined
}

/** The refusal without its sentences per Vorschlag, for a form that shows field errors at its fields. */
export function ohneVorschlagSaetze(error: unknown): unknown {
  if (!(error instanceof ApiError)) return error
  const fieldErrors = Object.fromEntries(Object.entries(error.fieldErrors).filter(([key]) => !key.startsWith(vorschlagPrefix))) as Record<string, string[]>
  return new ApiError(error.status, error.message, fieldErrors)
}

/**
 * After every step the Eingang reloads, and so does everything a confirmed Buchung counts in: the
 * Buchungen, the Belege (a rejection returns them to the Belegprüfung), the UVA, the
 * Einnahmen-Ausgaben-Rechnung and the list „Fehlt noch“ of the Vorlagen.
 */
function useVorschlagMutation<Variables, Result>(mandantId: string, change: (variables: Variables) => Promise<Result>) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: change,
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: vorschlaegeKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: belegeKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: uvaKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: einnahmenAusgabenKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: [...stammdatenKey(mandantId, 'vorlagen'), 'fehlend'] }),
      ]),
  })
}

/** All or none; a refusal names each Vorschlag that stopped it (`abgelehnteVorschlaege`). */
export const useConfirmVorschlaege = (mandantId: string) =>
  useVorschlagMutation(mandantId, (vorschlaege: VorschlagBestaetigung[]) => confirmVorschlaege(mandantId, vorschlaege))

/** Answers with the rejected Vorschläge, to hand back for undo (`zurWiederherstellung`). */
export const useRejectVorschlaege = (mandantId: string) =>
  useVorschlagMutation(mandantId, (vorschlaege: VorschlagVersion[]) => rejectVorschlaege(mandantId, vorschlaege))

/** Undo of confirming: the Buchungen with the versions the confirmation answered with. */
export const useUnconfirmVorschlaege = (mandantId: string) =>
  useVorschlagMutation(mandantId, (buchungen: VorschlagVersion[]) => unconfirmVorschlaege(mandantId, buchungen))

/** Undo of rejecting. */
export const useRestoreVorschlaege = (mandantId: string) =>
  useVorschlagMutation(mandantId, (vorschlaege: VorschlagWiederherstellung[]) => restoreVorschlaege(mandantId, vorschlaege))
