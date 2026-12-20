import { useQuery } from '@tanstack/react-query'
import { getRouteApi, Link } from '@tanstack/react-router'
import { useEffect, useRef, useState } from 'react'
import {
  moeglicheDoppelteQuery,
  useNichtDoppelt,
  useNichtDoppeltZuruecknehmen,
  type BuchungKurzform,
  type DoppeltesPaar,
  type Zusammengefuehrt,
} from '../api/buchungen.ts'
import { errorText } from '../api/queries.ts'
import { useJahr, useMandantId } from '../app/mandantContext.ts'
import { Button, buttonLook } from '../ui/Button.tsx'
import { Disclosure } from '../ui/Disclosure.tsx'
import { EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { formatDateTime, formatEuro } from '../ui/format.ts'
import { PageHeader, Row, RowList, RowTitle } from '../ui/Layout.tsx'
import { useToast } from '../ui/Toast.tsx'
import { BelegeDialog } from './BelegeDialog.tsx'
import { PaarKarte } from './PaarKarte.tsx'
import { buchungName } from './texte.ts'
import { ZusammenfuehrenDialog } from './ZusammenfuehrenDialog.tsx'

const route = getRouteApi('/m/$mandantId/buchungen/doppelte')

/** Where the focus goes once the list has reloaded: the card now at a place of the list, or the card of a Buchung. */
type Fokus = { stelle: number } | { buchungId: string }

function enthaelt(paar: DoppeltesPaar, buchungId: string): boolean {
  return paar.bleibt.id === buchungId || paar.entfaellt.id === buchungId
}

/**
 * „Mögliche Doppelte“: the pairs of Buchungen of the year that the server takes for the same business case booked twice,
 * each with the two decisions a person can take – merge them into one after a preview, or keep both („ist nicht
 * doppelt“). Nothing happens by itself. Below, the pairs called not double, to bring back.
 */
export function DoppeltePage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const { paar: paarAusAdresse } = route.useSearch()
  const liste = useQuery(moeglicheDoppelteQuery(mandantId, jahr))
  const nichtDoppelt = useNichtDoppelt(mandantId)
  const zuruecknehmen = useNichtDoppeltZuruecknehmen(mandantId)
  const toast = useToast()

  const [vorschauFuer, setVorschauFuer] = useState<DoppeltesPaar | null>(null)
  const [belegeVon, setBelegeVon] = useState<BuchungKurzform | null>(null)
  const [zusammengefuehrt, setZusammengefuehrt] = useState<Zusammengefuehrt | null>(null)
  const [fehler, setFehler] = useState<string | null>(null)
  const [verworfeneOffen, setVerworfeneOffen] = useState(false)
  const [fokus, setFokus] = useState<Fokus | null>(null)

  const karten = useRef(new Map<string, HTMLElement>())
  const leer = useRef<HTMLDivElement>(null)
  const gezeigtesPaar = useRef<string | undefined>(undefined)
  // Each decision sets a new Fokus object; this remembers the one already carried out.
  const fokusErledigt = useRef<Fokus | null>(null)

  const paare = liste.data?.paare
  const verworfene = liste.data?.nichtDoppelt ?? []

  // The pair the address names (from the mark in the Buchungsliste): scrolled to and focused once it is there.
  useEffect(() => {
    if (!paare || !paarAusAdresse || gezeigtesPaar.current === paarAusAdresse) return
    const paar = paare.find((eintrag) => enthaelt(eintrag, paarAusAdresse))
    const karte = paar ? karten.current.get(paar.bleibt.id) : undefined
    if (!karte) return
    // After the router has restored the scroll position of the new page, which would move the card out of view again.
    const frame = window.setTimeout(() => {
      gezeigtesPaar.current = paarAusAdresse
      karte.scrollIntoView({ block: 'center' })
      karte.focus({ preventScroll: true })
    })
    return () => window.clearTimeout(frame)
  }, [paare, paarAusAdresse])

  // After a decision the card is gone or back: the focus goes to the next pair, or to the empty state.
  useEffect(() => {
    if (!fokus || !paare || liste.isFetching || fokusErledigt.current === fokus) return
    fokusErledigt.current = fokus
    const paar = 'stelle' in fokus ? paare[Math.min(fokus.stelle, paare.length - 1)] : paare.find((eintrag) => enthaelt(eintrag, fokus.buchungId))
    const ziel = paar ? karten.current.get(paar.bleibt.id) : leer.current
    ziel?.focus()
  }, [fokus, paare, liste.isFetching])

  function nichtDoppeltMerken(paar: DoppeltesPaar, stelle: number) {
    setFehler(null)
    setZusammengefuehrt(null)
    nichtDoppelt
      .mutateAsync({ buchungId: paar.bleibt.id, andereBuchungId: paar.entfaellt.id })
      .then((entscheidung) => {
        setFokus({ stelle })
        toast({
          text: 'Als „nicht doppelt“ gemerkt. Beide Buchungen bleiben, wie sie sind.',
          undo: () => {
            zuruecknehmen
              .mutateAsync(entscheidung.id)
              .then(() => setFokus({ buchungId: paar.bleibt.id }))
              .catch((error: unknown) => setFehler(errorText(error)))
          },
        })
      })
      .catch((error: unknown) => setFehler(errorText(error)))
  }

  function wiederZeigen(paar: DoppeltesPaar) {
    const entscheidung = paar.nichtDoppelt
    if (!entscheidung) return
    setFehler(null)
    zuruecknehmen
      .mutateAsync(entscheidung.id)
      .then(() => {
        toast({ text: 'Das Paar steht wieder oben in der Liste.' })
        setFokus({ buchungId: paar.bleibt.id })
      })
      .catch((error: unknown) => setFehler(errorText(error)))
  }

  function nachZusammenfuehren(paar: DoppeltesPaar, ergebnis: Zusammengefuehrt) {
    const stelle = paare?.findIndex((eintrag) => eintrag.bleibt.id === paar.bleibt.id) ?? 0
    setVorschauFuer(null)
    setFehler(null)
    setZusammengefuehrt(ergebnis)
    setFokus({ stelle: Math.max(stelle, 0) })
    toast({ text: 'Zusammengeführt. Der Geschäftsfall zählt jetzt nur noch einmal.' })
  }

  return (
    <>
      <PageHeader
        title="Mögliche Doppelte"
        lead={`Buchungen ${jahr}, die wahrscheinlich denselben Geschäftsfall zweimal zählen – etwa einmal aus der Bankzeile und einmal aus dem Beleg gebucht. Es geschieht nichts von selbst: Sie entscheiden je Paar.`}
        actions={
          <Link to="/m/$mandantId/buchungen" params={{ mandantId }} className={buttonLook()}>
            Zur Buchungsliste
          </Link>
        }
      />

      {liste.isPending ? (
        <Loading className="mt-8">Mögliche Doppelte werden gesucht …</Loading>
      ) : liste.error ? (
        <Notice kind="error" className="mt-8">
          Die Liste ließ sich nicht laden: {errorText(liste.error)}
        </Notice>
      ) : (
        <div className="mt-8 grid gap-6">
          {zusammengefuehrt ? (
            <Notice kind="success">
              Zusammengeführt: Es bleibt {buchungName(zusammengefuehrt.buchung)}, {zusammengefuehrt.entfallen.belegnummer || 'die andere Buchung'} ist
              gelöscht.{' '}
              <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: zusammengefuehrt.buchung.id }}>
                Zusammengeführte Buchung öffnen
              </Link>
            </Notice>
          ) : null}
          {fehler ? <Notice kind="error">{fehler}</Notice> : null}

          {liste.data.paare.length > 0 ? (
            <>
              <p className="max-w-prose text-ink-muted">
                „Zusammenführen“ macht aus zwei Buchungen eine: Die bleibende bekommt Beleg, Bankzeile und Zahlung der anderen, die andere wird gelöscht –
                ohne Storno, denn sie war nie richtig. Vorher zeigt eine Vorschau, was genau passiert.
              </p>
              <ul aria-label={`Mögliche Doppelte ${jahr}`} className="grid gap-5">
                {liste.data.paare.map((paar, stelle) => (
                  <li key={paar.bleibt.id}>
                    <PaarKarte
                      mandantId={mandantId}
                      paar={paar}
                      hervorgehoben={paarAusAdresse !== undefined && enthaelt(paar, paarAusAdresse)}
                      cardRef={(element) => {
                        if (element) karten.current.set(paar.bleibt.id, element)
                        else karten.current.delete(paar.bleibt.id)
                      }}
                      beschaeftigt={nichtDoppelt.isPending && nichtDoppelt.variables.buchungId === paar.bleibt.id}
                      onZusammenfuehren={() => {
                        setZusammengefuehrt(null)
                        setVorschauFuer(paar)
                      }}
                      onNichtDoppelt={() => nichtDoppeltMerken(paar, stelle)}
                      onBelegAnsehen={setBelegeVon}
                    />
                  </li>
                ))}
              </ul>
            </>
          ) : (
            <div ref={leer} tabIndex={-1} className="rounded-card">
              <EmptyState title="Keine doppelten Buchungen gefunden.">
                {verworfene.length > 0
                  ? `Außer den Paaren unten, die als nicht doppelt gemerkt sind, sieht im Jahr ${jahr} keine Buchung so aus, als wäre derselbe Geschäftsfall zweimal gebucht.`
                  : `Im Jahr ${jahr} sieht keine Buchung so aus, als wäre derselbe Geschäftsfall zweimal gebucht.`}{' '}
                Die Anwendung sucht bei jedem Öffnen dieser Seite neu.
              </EmptyState>
            </div>
          )}

          {verworfene.length > 0 ? (
            <section aria-label="Als nicht doppelt gemerkt" className="mt-4">
              <Disclosure
                label={`Als nicht doppelt gemerkt (${verworfene.length})`}
                summary="Paare, bei denen entschieden wurde, dass es zwei verschiedene Geschäftsfälle sind. Sie lassen sich wieder zeigen."
                open={verworfeneOffen}
                onOpenChange={setVerworfeneOffen}
              >
                <RowList>
                  {verworfene.map((paar) => (
                    <Row key={paar.nichtDoppelt?.id ?? paar.bleibt.id}>
                      <RowTitle
                        title={`${paar.bleibt.partnerName || 'Unbekannter Partner'} · ${formatEuro(paar.bleibt.brutto)}`}
                        sub={
                          <>
                            {buchungName(paar.bleibt)} und {buchungName(paar.entfaellt)}
                            {paar.nichtDoppelt
                              ? ` · gemerkt am ${formatDateTime(paar.nichtDoppelt.entschiedenAm)}${paar.nichtDoppelt.entschiedenVon ? ` von ${paar.nichtDoppelt.entschiedenVon}` : ''}`
                              : null}
                          </>
                        }
                      />
                      <Button size="sm" onClick={() => wiederZeigen(paar)} disabled={zuruecknehmen.isPending}>
                        Wieder zeigen
                      </Button>
                    </Row>
                  ))}
                </RowList>
              </Disclosure>
            </section>
          ) : null}
        </div>
      )}

      {vorschauFuer ? (
        <ZusammenfuehrenDialog
          mandantId={mandantId}
          paar={vorschauFuer}
          onClose={() => setVorschauFuer(null)}
          onZusammengefuehrt={(ergebnis) => nachZusammenfuehren(vorschauFuer, ergebnis)}
        />
      ) : null}
      {belegeVon ? (
        <BelegeDialog mandantId={mandantId} buchungId={belegeVon.id} titel={`Beleg von ${buchungName(belegeVon)}`} onClose={() => setBelegeVon(null)} />
      ) : null}
    </>
  )
}
