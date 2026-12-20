import { useQueries } from '@tanstack/react-query'
import { useState } from 'react'
import { bankzeileQuery } from '../../api/bank.ts'
import type { BuchungView } from '../../api/buchungen.ts'
import { Button } from '../../ui/Button.tsx'
import { Dialog, DialogActions } from '../../ui/Dialog.tsx'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import { formatDate, formatEuro } from '../../ui/format.ts'
import { bruttoVon, fehlerText } from './zahlungRegeln.ts'

/** „Ausgabe RE-0042 · Muster GmbH“: the Buchung as the confirmation names it. */
export function loeschTitel(buchung: Pick<BuchungView, 'art' | 'belegnummer' | 'partnerName' | 'stornoVonId'>): string {
  return `${buchung.stornoVonId ? 'Storno' : buchung.art} ${buchung.belegnummer}${buchung.partnerName ? ` · ${buchung.partnerName}` : ''}`
}

/**
 * Asks before deleting a Buchung for good. Offered only where the server deletes it: confirmed, not reported, not from an
 * invoice or a yearly transfer, not cancelled, and without a Beleg (the server keeps a Buchung that a Beleg proves). Its
 * Bankzeilen are not deleted: a line that paid only this Buchung is ungeklärt again (docs/BANKIMPORT.md).
 */
export function LoeschenDialog({
  mandantId,
  buchung,
  onClose,
  onLoeschen,
}: {
  mandantId: string
  buchung: BuchungView
  onClose: () => void
  /** Deletes; rejects with the server's refusal. */
  onLoeschen: () => Promise<void>
}) {
  // Whether a line pays other Buchungen too: then it stays assigned to them.
  const zeilen = useQueries({ queries: buchung.bankzeilen.map((zeile) => bankzeileQuery(mandantId, zeile.id)) })
  const [fehler, setFehler] = useState<string | null>(null)
  const [laeuft, setLaeuft] = useState(false)

  function loeschen() {
    setLaeuft(true)
    setFehler(null)
    onLoeschen().catch((error: unknown) => {
      setFehler(fehlerText(error))
      setLaeuft(false)
    })
  }

  return (
    <Dialog title={`${loeschTitel(buchung)} löschen?`} description={`Vom ${formatDate(buchung.belegdatum)} über ${formatEuro(bruttoVon(buchung))}.`} onClose={onClose}>
      <div className="grid gap-3">
        <p>
          {buchung.original
            ? `Damit ist das Storno zurückgenommen: ${buchung.original.belegnummer} vom ${formatDate(buchung.original.datum)} zählt wieder.`
            : 'Die Buchung verschwindet aus der Liste und allen Auswertungen, als wäre sie nie erfasst worden. Im Änderungsprotokoll bleibt sie vermerkt.'}
        </p>
        <p>An ihr hängt kein Beleg.</p>
        {buchung.bankzeilen.map((zeile, index) => {
          const bank = zeilen[index]
          const andere = (bank?.data?.zuordnungen ?? []).filter((zuordnung) => zuordnung.buchungId !== buchung.id && !zuordnung.fehlt)
          const am = `Die Bankzeile vom ${formatDate(zeile.buchungsdatum)} über ${formatEuro(zeile.betrag)}`
          return bank?.isPending ? (
            <Loading key={zeile.id}>Die Bankzeile wird geladen …</Loading>
          ) : (
            <p key={zeile.id}>
              {andere.length > 0
                ? `${am} bezahlt auch ${andere.map((zuordnung) => zuordnung.belegnummer ?? 'eine weitere Buchung').join(', ')} und bleibt dort zugeordnet.`
                : `${am} ist danach wieder ungeklärt und lässt sich auf der Bankseite einer anderen Buchung zuordnen.`}
            </p>
          )
        })}
        <p className="font-semibold">Das lässt sich nicht rückgängig machen.</p>
        {fehler ? <Notice kind="error">{fehler}</Notice> : null}
        <DialogActions>
          <Button onClick={onClose} autoFocus>
            Abbrechen
          </Button>
          <Button variant="danger" disabled={laeuft} onClick={loeschen}>
            {laeuft ? 'Wird gelöscht …' : 'Löschen'}
          </Button>
        </DialogActions>
      </div>
    </Dialog>
  )
}
