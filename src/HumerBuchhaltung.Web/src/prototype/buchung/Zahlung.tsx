import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useId, useRef, useState } from 'react'
import { bankUebersichtQuery, bankzeileQuery, useZuordnen, useZuruecknehmen, type Bankbewegung } from '../../api/bank.ts'
import type { BuchungBankzeile, BuchungView } from '../../api/buchungen.ts'
import { Button, buttonLook } from '../../ui/Button.tsx'
import { Dialog, DialogActions } from '../../ui/Dialog.tsx'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import { formatDate, formatEuro } from '../../ui/format.ts'
import { Amount } from '../../ui/Layout.tsx'
import { useToast } from '../../ui/Toast.tsx'
import { BankzeileWaehlen } from './BankzeileWaehlen.tsx'
import { useFokusDanach } from './useFokusDanach.ts'
import { zahlungswege } from './werte.ts'
import { bruttoVon, fehlerText, kannBankzeileBekommen, nochOhneBankzeile } from './zahlungRegeln.ts'

/**
 * The state of the payment in one sentence: paid when and how, or unpaid. `zaehltGesagt`: the page says where the Buchung
 * counts already (the server's sentence), so an unpaid one does not say it a second time.
 */
function zahlungsSatz(buchung: BuchungView, zaehltGesagt: boolean): string {
  const zeilen = buchung.bankzeilen.length
  if (buchung.zahlungsdatum) {
    const am = `Bezahlt am ${formatDate(buchung.zahlungsdatum)}`
    if (zeilen > 0) return buchung.zahlungsweg === 'Bank' ? `${am} · über die Bank` : `${am} · ${zahlungswege[buchung.zahlungsweg].label}`
    return buchung.zahlungsweg === 'Bank' ? `${am} · von Hand eingetragen` : `${am} · ${zahlungswege[buchung.zahlungsweg].label} · von Hand eingetragen`
  }
  if (zeilen > 0) {
    const gedeckt = Math.abs(bruttoVon(buchung)) - Math.abs(nochOhneBankzeile(buchung))
    const bisher = `Unbezahlt – bisher ${formatEuro(gedeckt)} von ${formatEuro(Math.abs(bruttoVon(buchung)))} über die Bank`
    return zaehltGesagt ? `${bisher}.` : `${bisher}; zählt erst mit der vollen Zahlung.`
  }
  return zaehltGesagt ? 'Unbezahlt.' : 'Unbezahlt – zählt erst mit der Zahlung.'
}

/**
 * „Zahlung“ of an opened Buchung: whether and how it is paid, the Bankzeilen that prove it (each to look at on the bank page
 * and, where the bank page allows it, to let go), and the ways to pay it: link an ungeklärte Bankzeile, or enter the date
 * by hand in the form. Every step goes through the bank page's own calls.
 */
export function Zahlung({
  mandantId,
  buchung,
  zaehltGesagt = false,
  onZahlungsdatumEintragen,
}: {
  mandantId: string
  buchung: BuchungView
  /** The page shows the server's sentence where the Buchung counts; the payment does not repeat it. */
  zaehltGesagt?: boolean
  /** Leads to the Zahlungsdatum of the form; absent while the Buchung cannot be changed here. */
  onZahlungsdatumEintragen?: () => void
}) {
  const id = useId()
  const toast = useToast()
  const fokusDanach = useFokusDanach()
  const eigeneUeberschrift = useRef<HTMLHeadingElement>(null)
  const verknuepfenKnopf = useRef<HTMLButtonElement>(null)
  const uebersicht = useQuery(bankUebersichtQuery(mandantId))
  const zuruecknehmen = useZuruecknehmen(mandantId)
  const zuordnen = useZuordnen(mandantId)
  const [waehlen, setWaehlen] = useState(false)
  const [loesen, setLoesen] = useState<BuchungBankzeile | null>(null)

  const mitKonto = (uebersicht.data?.konten ?? []).some((konto) => konto.isActive)
  const verknuepfbar = mitKonto && kannBankzeileBekommen(buchung)
  const fehlt = nochOhneBankzeile(buchung)
  const unbezahlt = !buchung.zahlungsdatum

  /** After a step the button that opened it may be gone; then the heading of the section takes the focus. */
  function fokusDanachZurUeberschrift(knopf?: HTMLElement | null) {
    fokusDanach(() => {
      if (!knopf?.isConnected) eigeneUeberschrift.current?.focus()
    })
  }

  function verknuepft(zeile: Bankbewegung) {
    setWaehlen(false)
    fokusDanachZurUeberschrift(verknuepfenKnopf.current)
    toast({
      text: `Bankzeile vom ${formatDate(zeile.buchungsdatum)} verknüpft.`,
      undo: zeile.zuruecknehmbar
        ? () =>
            zuruecknehmen.mutate(
              { id: zeile.id, version: zeile.version },
              { onSuccess: () => toast({ text: 'Verknüpfung gelöst. Die Bankzeile ist wieder ungeklärt.' }), onError: (error) => toast({ text: fehlerText(error) }) },
            )
        : undefined,
    })
  }

  function geloest(vorher: Bankbewegung, nachher: Bankbewegung) {
    setLoesen(null)
    fokusDanachZurUeberschrift(null)
    // „Rückgängig“ assigns the line again exactly as before: to the same Buchungen with the same parts, and with the
    // payment day of the bank where the line had set it.
    const zahlungGesetzt = vorher.zuordnungen.some((zuordnung) => zuordnung.zahlungGesetzt)
    toast({
      text: 'Verknüpfung gelöst. Die Bankzeile ist wieder ungeklärt.',
      undo: () =>
        zuordnen.mutate(
          [
            {
              bewegungId: nachher.id,
              version: nachher.version,
              posten: vorher.zuordnungen.map((zuordnung) => ({ buchungId: zuordnung.buchungId, betrag: vorher.zuordnungen.length > 1 ? zuordnung.betrag : null })),
              zahlungsdatumUebernehmen: zahlungGesetzt,
              merken: false,
            },
          ],
          { onError: (error) => toast({ text: fehlerText(error) }) },
        ),
    })
  }

  return (
    <section id="zahlung" aria-labelledby={`${id}-titel`} className="grid scroll-mt-24 gap-4 rounded-card border border-line bg-surface p-4 sm:p-5">
      <div className="grid gap-1">
        <h2
          id={`${id}-titel`}
          ref={eigeneUeberschrift}
          tabIndex={-1}
          className="scroll-mt-24 text-xl"
        >
          Zahlung
        </h2>
        <p className="text-lg">{zahlungsSatz(buchung, zaehltGesagt)}</p>
        {buchung.bankzeilen.length > 0 && fehlt !== 0 && !unbezahlt ? (
          <p className="text-sm text-ink-muted">Davon noch ohne Bankzeile: {formatEuro(Math.abs(fehlt))}</p>
        ) : null}
      </div>

      {buchung.bankzeilen.length > 0 ? (
        <ul aria-label="Bankzeilen" className="divide-y divide-line rounded-card border border-line">
          {buchung.bankzeilen.map((zeile) => (
            <li key={zeile.id} className="grid gap-2 px-4 py-3">
              <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
                <span className="min-w-0 text-sm text-ink-muted [overflow-wrap:anywhere]">
                  {zeile.bankkontoLabel} · <span className="tabular-nums">{formatDate(zeile.buchungsdatum)}</span>
                </span>
                <Amount value={zeile.betrag} className="font-semibold" />
              </div>
              <p className="line-clamp-2 [overflow-wrap:anywhere]">{zeile.text}</p>
              <div className="flex flex-wrap items-center gap-2">
                <Link
                  to="/m/$mandantId/bank"
                  params={{ mandantId }}
                  search={{ konto: zeile.bankkontoId, filter: 'Geklaert' }}
                  className={buttonLook({ size: 'sm' })}
                  aria-label={`Bankzeile vom ${formatDate(zeile.buchungsdatum)} auf der Bankseite ansehen`}
                >
                  Ansehen
                </Link>
                {zeile.zuruecknehmbar ? (
                  <Button size="sm" onClick={() => setLoesen(zeile)} aria-label={`Verknüpfung mit der Bankzeile vom ${formatDate(zeile.buchungsdatum)} lösen`}>
                    Verknüpfung lösen
                  </Button>
                ) : (
                  <span className="text-sm text-ink-muted">Lösen geht hier gerade nicht; warum, steht auf der Bankseite bei der Bankzeile.</span>
                )}
              </div>
            </li>
          ))}
        </ul>
      ) : null}

      {verknuepfbar || (unbezahlt && onZahlungsdatumEintragen) ? (
        <div className="flex flex-wrap gap-2 max-sm:[&>*]:flex-1">
          {verknuepfbar ? (
            <Button ref={verknuepfenKnopf} onClick={() => setWaehlen(true)}>
              Bankzeile verknüpfen
            </Button>
          ) : null}
          {unbezahlt && onZahlungsdatumEintragen ? <Button onClick={onZahlungsdatumEintragen}>Zahlungsdatum eintragen</Button> : null}
        </div>
      ) : null}

      {waehlen ? <BankzeileWaehlen mandantId={mandantId} buchung={buchung} onVerknuepft={verknuepft} onClose={() => setWaehlen(false)} /> : null}
      {loesen ? <VerknuepfungLoesen mandantId={mandantId} buchung={buchung} zeile={loesen} onGeloest={geloest} onClose={() => setLoesen(null)} /> : null}
    </section>
  )
}

/**
 * Asks before letting go of a Bankzeile: in one sentence what happens to the payment day (docs/BANKIMPORT.md,
 * „Zurücknehmen“: a payment the line set goes back to how it was before; one that was there already stays), and that the
 * line is ungeklärt again – for every Buchung it pays.
 */
function VerknuepfungLoesen({
  mandantId,
  buchung,
  zeile,
  onGeloest,
  onClose,
}: {
  mandantId: string
  buchung: BuchungView
  zeile: BuchungBankzeile
  onGeloest: (vorher: Bankbewegung, nachher: Bankbewegung) => void
  onClose: () => void
}) {
  // The line as the bank page knows it: its version, its assignments and whether one of them set the payment.
  const bank = useQuery(bankzeileQuery(mandantId, zeile.id))
  const zuruecknehmen = useZuruecknehmen(mandantId)
  const [fehler, setFehler] = useState<string | null>(null)

  const zuordnung = bank.data?.zuordnungen.find((eintrag) => eintrag.buchungId === buchung.id)
  const andere = (bank.data?.zuordnungen ?? []).filter((eintrag) => eintrag.buchungId !== buchung.id)

  const datumSatz = !bank.data
    ? null
    : zuordnung?.zahlungGesetzt && buchung.zahlungsdatum
      ? `Das Zahlungsdatum ${formatDate(buchung.zahlungsdatum)} kam mit dieser Bankzeile und wird wieder entfernt: Die Buchung bekommt den Zahlungsstand von vor dem Verknüpfen zurück – war sie da unbezahlt, ist sie es wieder.`
      : buchung.zahlungsdatum
        ? `Das Zahlungsdatum ${formatDate(buchung.zahlungsdatum)} bleibt; es kam nicht mit dieser Bankzeile.`
        : `Die Buchung bleibt unbezahlt; dieser Teil von ${formatEuro(Math.abs(zeile.betrag))} fehlt dann wieder.`

  function loesen() {
    if (!bank.data) return
    const vorher = bank.data
    setFehler(null)
    zuruecknehmen.mutate({ id: vorher.id, version: vorher.version }, { onSuccess: (nachher) => onGeloest(vorher, nachher), onError: (error) => setFehler(fehlerText(error)) })
  }

  return (
    <Dialog title="Verknüpfung lösen?" description={`Bankzeile vom ${formatDate(zeile.buchungsdatum)} über ${formatEuro(zeile.betrag)} · ${zeile.bankkontoLabel}`} onClose={onClose}>
      <div className="grid gap-4">
        {bank.isPending ? (
          <Loading>Die Bankzeile wird geladen …</Loading>
        ) : bank.isError ? (
          <Notice kind="error">{fehlerText(bank.error)}</Notice>
        ) : (
          <>
            <p>{datumSatz}</p>
            {andere.length > 0 ? (
              <p>
                Die Bankzeile bezahlt auch {andere.map((eintrag) => eintrag.belegnummer ?? 'eine weitere Buchung').join(', ')}; die Verknüpfung löst sich dort ebenso.
              </p>
            ) : null}
            <p>Die Bankzeile ist danach wieder ungeklärt und lässt sich neu zuordnen.</p>
            {bank.data.hinweis ? <p className="text-sm text-ink-muted">{bank.data.hinweis}</p> : null}
          </>
        )}
        {fehler ? <Notice kind="error">{fehler}</Notice> : null}
        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          <Button variant="primary" disabled={!bank.data || zuruecknehmen.isPending} onClick={loesen}>
            {zuruecknehmen.isPending ? 'Wird gelöst …' : 'Verknüpfung lösen'}
          </Button>
        </DialogActions>
      </div>
    </Dialog>
  )
}
