import { useQuery, useQueryClient } from '@tanstack/react-query'
import { getRouteApi, useLocation } from '@tanstack/react-router'
import { CircleCheck, RefreshCw } from 'lucide-react'
import { useEffect, useRef, useState, type ReactNode } from 'react'
import { durchsichtLaeuftQuery, pruefungKeys, pruefungQuery, useEntscheidungZuruecknehmen, type Pruefhinweis, type Pruefung } from '../api/pruefung.ts'
import { errorText } from '../api/queries.ts'
import { useJahr, useMandantId } from '../app/mandantContext.ts'
import { Button, buttonLook, TextButton } from '../ui/Button.tsx'
import { cx } from '../ui/cx.ts'
import { Disclosure } from '../ui/Disclosure.tsx'
import { Badge, Loading, Notice } from '../ui/Feedback.tsx'
import { formatCount, formatDate, formatDateTime } from '../ui/format.ts'
import { Card, PageHeader, Section } from '../ui/Layout.tsx'
import { Segmented } from '../ui/Segmented.tsx'
import { useToast } from '../ui/Toast.tsx'
import { EntscheidenDialog } from './EntscheidenDialog.tsx'
import { ImAssistentenKlaeren } from './ImAssistentenKlaeren.tsx'
import { KiDurchsicht } from './KiDurchsicht.tsx'
import { schwereLead, schwereReihenfolge, schwereTitel, schwereTon, zahlenText } from './texte.ts'
import { VerweisLink } from './VerweisLink.tsx'

const route = getRouteApi('/m/$mandantId/pruefung')

/** How many hints of one rule show before „Alle anzeigen“. */
const sichtbarJeRegel = 3

/**
 * Where the hints of the page belong: the Mandant, the scope of the run, the hint to show again (back from the Assistent), and
 * whether the Assistent can be asked at all (its language model is set up).
 */
interface Ort {
  mandantId: string
  jahr: number
  zeitraum: string | null
  ziel: string | undefined
  assistent: boolean
}

/**
 * The Prüfung of a year or of one Voranmeldungszeitraum: on top, calmly, where it stands; below, the open hints of the fixed
 * rules by severity, grouped by rule, each with its sentence, the records it is about, „Bewusst so …“ and „Im Assistenten
 * klären“; then the review by the language model, only on request, with its conjectures; at the end, folded, what was
 * decided. Opening the page runs the Prüfung; nothing here changes a Buchung.
 */
export function PruefungPage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const navigate = route.useNavigate()
  const { zeitraum } = route.useSearch()
  const lauf = useQuery(pruefungQuery(mandantId, jahr, zeitraum))
  useDurchsichtAbwarten(mandantId, lauf.data, lauf.dataUpdatedAt)
  // Back from a thread of the Assistent: the hint it was about is shown and marked (handed over in the history, not the address).
  const ziel = useLocation({ select: (location) => location.state.pruefhinweis })
  const [entscheiden, setEntscheiden] = useState<readonly Pruefhinweis[] | null>(null)
  const toast = useToast()

  return (
    <>
      <PageHeader
        title="Prüfung"
        lead="Feste Regeln suchen in den Buchungen nach Auffälligem: vor dem Melden einer UVA und vor dem Jahresabschluss. Geändert wird hier nichts."
        actions={
          <Button onClick={() => void lauf.refetch()} disabled={lauf.isFetching}>
            <RefreshCw aria-hidden="true" className="size-4" />
            Erneut prüfen
          </Button>
        }
      />

      {lauf.data && lauf.data.zeitraeume.length > 0 ? (
        <Segmented
          className="mt-8"
          label="Umfang der Prüfung"
          value={zeitraum ?? 'jahr'}
          onValueChange={(wert) => void navigate({ search: (vorher) => ({ ...vorher, zeitraum: wert === 'jahr' ? undefined : wert }), replace: true })}
          options={[
            { value: 'jahr', label: `Ganzes Jahr ${jahr}` },
            ...lauf.data.zeitraeume.map((entry) => ({ value: entry.kennung, label: kurz(entry.kennung, entry.bezeichnung) })),
          ]}
        />
      ) : null}

      {lauf.isPending ? (
        <Loading className="mt-8">Die Buchungen werden geprüft …</Loading>
      ) : lauf.error ? (
        <Notice kind="error" className="mt-8">
          {errorText(lauf.error)}
        </Notice>
      ) : (
        <Inhalt
          ort={{ mandantId, jahr: lauf.data.jahr, zeitraum: lauf.data.zeitraum, ziel, assistent: lauf.data.durchsicht.verfuegbar }}
          pruefung={lauf.data}
          onEntscheiden={setEntscheiden}
          onZurueckgenommen={() => toast({ text: 'Entscheidung zurückgenommen.' })}
        />
      )}

      {entscheiden && lauf.data ? (
        <EntscheidenDialog
          mandantId={mandantId}
          jahr={jahr}
          zeitraum={zeitraum}
          hinweise={entscheiden}
          onClose={() => setEntscheiden(null)}
          onDone={(anzahl) => {
            setEntscheiden(null)
            toast({ text: anzahl === 1 ? 'Als bewusst so vermerkt.' : `${anzahl} Hinweise als bewusst so vermerkt.` })
          }}
        />
      ) : null}
    </>
  )
}

/**
 * While a review by the language model runs (started here, in another tab or by another person), asks the slim question
 * whether it still runs every few seconds – not the whole Prüfung, which would record a run each time – and once it ended,
 * runs the Prüfung once more to show its conjectures.
 */
function useDurchsichtAbwarten(mandantId: string, pruefung: Pruefung | undefined, gelesenAm: number) {
  const queryClient = useQueryClient()
  const laeuft = pruefung?.durchsicht.laeuft === true
  const frage = useQuery({ ...durchsichtLaeuftQuery(mandantId), enabled: laeuft, refetchInterval: (query) => (query.state.data?.laeuft === false ? false : 5000) })
  // Only an answer newer than the Prüfung shown counts: an older „ended“ from the cache would run the Prüfung again and again.
  const beendet = laeuft && frage.data?.laeuft === false && frage.dataUpdatedAt > gelesenAm
  useEffect(() => {
    if (beendet) void queryClient.invalidateQueries({ queryKey: pruefungKeys.laeufe(mandantId) })
  }, [beendet, queryClient, mandantId])
}

/** „Q3“ for a quarter, the month's name for a month; the whole label on wider screens. */
function kurz(kennung: string, bezeichnung: string) {
  const quartal = /-Q(\d)$/.exec(kennung)
  return (
    <>
      <span className="sm:hidden">{quartal ? `Q${quartal[1]}` : bezeichnung.slice(0, 3)}</span>
      <span className="max-sm:hidden">{bezeichnung}</span>
    </>
  )
}

function Inhalt({
  ort,
  pruefung,
  onEntscheiden,
  onZurueckgenommen,
}: {
  ort: Ort
  pruefung: Pruefung
  onEntscheiden: (hinweise: readonly Pruefhinweis[]) => void
  onZurueckgenommen: () => void
}) {
  const sauber = pruefung.zahlen.offen === 0
  const regeln = pruefung.offen.filter((hinweis) => hinweis.quelle === 'Regel')
  const vermutet = pruefung.offen.filter((hinweis) => hinweis.quelle !== 'Regel')
  const zielGefunden = ort.ziel === undefined || [...pruefung.offen, ...pruefung.entschieden, ...pruefung.ueberholt].some((hinweis) => hinweis.schluessel === ort.ziel)
  return (
    <>
      <Card className="mt-8 p-5 sm:p-6">
        <p className="flex items-center gap-2 text-2xl font-semibold">
          {sauber ? <CircleCheck aria-hidden="true" className="size-7 shrink-0 text-accent" /> : null}
          {zahlenText(pruefung.zahlen)}
        </p>
        <p className="mt-2 text-ink-muted">
          {pruefung.bezeichnung}, {formatDate(pruefung.von)} bis {formatDate(pruefung.bis)}
          {pruefung.zahlen.entschieden > 0 ? ` · ${formatCount(pruefung.zahlen.entschieden, 'Hinweis', 'Hinweise')} bewusst so entschieden` : ''}
          {pruefung.zahlen.vermutungen > 0 ? ` · ${formatCount(pruefung.zahlen.vermutungen, 'Vermutung', 'Vermutungen')} der KI` : ''}
          {pruefung.vorherigerLauf ? ` · zuletzt geprüft ${formatDateTime(pruefung.vorherigerLauf.am)}${pruefung.vorherigerLauf.von ? ` von ${pruefung.vorherigerLauf.von}` : ''}` : ''}
        </p>
        {!pruefung.regelwerk ? (
          <Notice kind="warning" className="mt-4">
            Für {pruefung.jahr} gibt es noch kein Regelwerk; Steuersätze und Grenzen dieses Jahres werden deshalb nicht geprüft.
          </Notice>
        ) : null}
        {!zielGefunden ? (
          <Notice kind="info" className="mt-4">
            Der Prüfhinweis aus dem Assistenten wird hier nicht mehr gefunden. Vermutlich ist er inzwischen erledigt.
          </Notice>
        ) : null}
      </Card>

      {schwereReihenfolge.map((schwere) => {
        const hinweise = regeln.filter((hinweis) => hinweis.schwere === schwere)
        return hinweise.length === 0 ? null : (
          <Section key={schwere} title={`${schwereTitel[schwere]} (${hinweise.length})`} lead={schwereLead[schwere]}>
            <Gruppen ort={ort} hinweise={hinweise} onEntscheiden={onEntscheiden} />
          </Section>
        )
      })}

      <KiDurchsicht mandantId={ort.mandantId} pruefung={pruefung}>
        {vermutet.length > 0 ? <Gruppen ort={ort} hinweise={vermutet} onEntscheiden={onEntscheiden} /> : null}
        {pruefung.ueberholt.length > 0 ? <Ueberholt ort={ort} hinweise={pruefung.ueberholt} /> : null}
      </KiDurchsicht>

      {pruefung.entschieden.length > 0 ? <Entschieden ort={ort} hinweise={pruefung.entschieden} onZurueckgenommen={onZurueckgenommen} /> : null}
    </>
  )
}

/** Open hints grouped by rule in the order the server sends them. */
function Gruppen({ ort, hinweise, onEntscheiden }: { ort: Ort; hinweise: readonly Pruefhinweis[]; onEntscheiden: (hinweise: readonly Pruefhinweis[]) => void }) {
  const gruppen = new Map<string, Pruefhinweis[]>()
  hinweise.forEach((hinweis) => gruppen.set(hinweis.regel, [...(gruppen.get(hinweis.regel) ?? []), hinweis]))
  return (
    <div className="grid gap-6">
      {[...gruppen.values()].map((gruppe) => (
        <Regelgruppe key={gruppe[0]!.regel} ort={ort} hinweise={gruppe} onEntscheiden={onEntscheiden} />
      ))}
    </div>
  )
}

function Regelgruppe({ ort, hinweise, onEntscheiden }: { ort: Ort; hinweise: readonly Pruefhinweis[]; onEntscheiden: (hinweise: readonly Pruefhinweis[]) => void }) {
  // A hint to show again further down the group opens the whole group.
  const [alle, setAlle] = useState(() => hinweise.findIndex((hinweis) => hinweis.schluessel === ort.ziel) >= sichtbarJeRegel)
  const erster = hinweise[0]!
  const sichtbar = alle ? hinweise : hinweise.slice(0, sichtbarJeRegel)
  return (
    <div className="grid gap-3">
      <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2">
        <h3 className="flex items-center gap-2 text-lg font-semibold">
          <Badge tone={schwereTon[erster.schwere]}>{erster.titel}</Badge>
          {hinweise.length > 1 ? <span className="text-base font-normal text-ink-muted">{hinweise.length}</span> : null}
        </h3>
        {/* Several at once only for plain hints; the server refuses it for the rest. */}
        {hinweise.length > 1 && erster.schwere === 'Hinweis' ? (
          <TextButton onClick={() => onEntscheiden(hinweise)}>Alle {hinweise.length} bewusst so …</TextButton>
        ) : null}
      </div>
      <ul className="grid gap-3">
        {sichtbar.map((hinweis) => (
          <li key={hinweis.schluessel}>
            <HinweisKarte ort={ort} hinweis={hinweis} onEntscheiden={() => onEntscheiden([hinweis])} />
          </li>
        ))}
      </ul>
      {hinweise.length > sichtbarJeRegel ? (
        <div>
          <TextButton onClick={() => setAlle(!alle)}>{alle ? 'Weniger anzeigen' : `Alle ${hinweise.length} anzeigen`}</TextButton>
        </div>
      ) : null}
    </div>
  )
}

function HinweisKarte({ ort, hinweis, onEntscheiden }: { ort: Ort; hinweis: Pruefhinweis; onEntscheiden: () => void }) {
  const [hauptVerweis, ...weitere] = hinweis.verweise
  const { mandantId, jahr } = ort
  const markiert = istZiel(ort, hinweis)
  const ref = useZiel(markiert)
  return (
    <div ref={ref}>
      <Card className={cx('grid gap-3 p-4', markiert && 'ring-2 ring-accent')}>
        {markiert ? <p className="text-sm text-ink-muted">Der Prüfhinweis aus dem Assistenten:</p> : null}
        <p className="[overflow-wrap:anywhere]">{hinweis.text}</p>
        {hinweis.zustand === 'GeaendertSeitEntscheidung' && hinweis.entscheidung ? (
          <p className="rounded-control bg-warning-soft px-3 py-2 text-sm [overflow-wrap:anywhere]">
            Seit der Entscheidung geändert. Damals vermerkt: „{hinweis.entscheidung.begruendung}“ ({hinweis.entscheidung.von ? `${hinweis.entscheidung.von}, ` : ''}
            {formatDate(hinweis.entscheidung.am)})
          </p>
        ) : null}
        {weitere.length > 0 ? (
          <p className="text-sm text-ink-muted">
            Betrifft auch:{' '}
            {weitere.map((verweis, index) => (
              <span key={`${verweis.art}:${verweis.kennung}`}>
                {index > 0 ? ', ' : null}
                <VerweisLink mandantId={mandantId} jahr={jahr} verweis={verweis} />
              </span>
            ))}
          </p>
        ) : null}
        {/* On a phone the buttons wrap to the next line as a whole; each stays on one line. */}
        <div className="flex flex-wrap gap-2 [&>a]:whitespace-nowrap [&>button]:whitespace-nowrap">
          {hauptVerweis ? (
            <VerweisLink mandantId={mandantId} jahr={jahr} verweis={hauptVerweis} className={buttonLook({ size: 'sm' })}>
              Zum Vorgang
              <span className="sr-only">: {hauptVerweis.bezeichnung}</span>
            </VerweisLink>
          ) : null}
          <Button size="sm" variant="ghost" onClick={onEntscheiden}>
            Bewusst so …
          </Button>
          {ort.assistent ? <ImAssistentenKlaeren mandantId={mandantId} jahr={jahr} zeitraum={ort.zeitraum} hinweis={hinweis} /> : null}
        </div>
      </Card>
    </div>
  )
}

/** Whether this is the hint to show again (back from the Assistent). */
function istZiel(ort: Ort, hinweis: Pruefhinweis) {
  return ort.ziel !== undefined && ort.ziel === hinweis.schluessel
}

/** The element of the hint to show again, scrolled into view once. */
function useZiel(markiert: boolean) {
  const ref = useRef<HTMLDivElement>(null)
  useEffect(() => {
    if (!markiert) return
    // After the router has restored the scroll position of the new page; otherwise it would scroll back to the top.
    const zeit = window.setTimeout(() => ref.current?.scrollIntoView({ block: 'center' }), 150)
    return () => window.clearTimeout(zeit)
  }, [markiert])
  return ref
}

/**
 * Conjectures of the language model whose Buchung changed since its review, folded away at the end: the correction answered
 * them, they count nowhere and wait for nobody; the next review looks at the Buchung again.
 */
function Ueberholt({ ort, hinweise }: { ort: Ort; hinweise: readonly Pruefhinweis[] }) {
  const [offen, setOffen] = useState(() => hinweise.some((hinweis) => hinweis.schluessel === ort.ziel))
  return (
    <Disclosure
      label={`Buchung seit der Durchsicht geändert (${hinweise.length})`}
      summary="Diese Vermutungen zählen nicht mehr: Ihre Buchung wurde nach der Durchsicht geändert. Eine neue Durchsicht sieht sie wieder an."
      open={offen}
      onOpenChange={setOffen}
    >
      <ul className="grid gap-3">
        {hinweise.map((hinweis) => (
          <li key={hinweis.schluessel}>
            <EntschiedeneKarte ort={ort} hinweis={hinweis}>
              <p className="text-sm text-ink-muted">Buchung seit der Durchsicht geändert.</p>
            </EntschiedeneKarte>
          </li>
        ))}
      </ul>
    </Disclosure>
  )
}

/** What was decided „bewusst so“, folded away; each decision can be taken back. */
function Entschieden({ ort, hinweise, onZurueckgenommen }: { ort: Ort; hinweise: readonly Pruefhinweis[]; onZurueckgenommen: () => void }) {
  const { mandantId } = ort
  const [offen, setOffen] = useState(() => hinweise.some((hinweis) => hinweis.schluessel === ort.ziel))
  const zuruecknehmen = useEntscheidungZuruecknehmen(mandantId)
  const [fehler, setFehler] = useState<string | null>(null)
  return (
    <section className="mt-10">
      <Disclosure
        label={`Entschieden (${hinweise.length})`}
        summary="Bewusst so vermerkte Hinweise. Sie kommen wieder, sobald sich ihr Vorgang ändert."
        open={offen}
        onOpenChange={setOffen}
      >
        {fehler ? <Notice kind="error">{fehler}</Notice> : null}
        <ul className="grid gap-3">
          {hinweise.map((hinweis) => (
            <li key={hinweis.schluessel}>
              <EntschiedeneKarte ort={ort} hinweis={hinweis}>
                {hinweis.entscheidung ? (
                  <div>
                    <TextButton
                      disabled={zuruecknehmen.isPending}
                      onClick={() => {
                        setFehler(null)
                        zuruecknehmen.mutate(hinweis.entscheidung!, {
                          onSuccess: onZurueckgenommen,
                          onError: (error) => setFehler(errorText(error, 'Das hat nicht geklappt.')),
                        })
                      }}
                    >
                      Zurücknehmen
                    </TextButton>
                  </div>
                ) : null}
              </EntschiedeneKarte>
            </li>
          ))}
        </ul>
      </Disclosure>
    </section>
  )
}

function EntschiedeneKarte({ ort, hinweis, children }: { ort: Ort; hinweis: Pruefhinweis; children: ReactNode }) {
  const markiert = istZiel(ort, hinweis)
  const ref = useZiel(markiert)
  return (
    <div ref={ref}>
      <Card className={cx('grid gap-2 p-4', markiert && 'ring-2 ring-accent')}>
        <p className="flex flex-wrap items-center gap-2">
          <Badge>{hinweis.titel}</Badge>
          {hinweis.verweise[0] ? <VerweisLink mandantId={ort.mandantId} jahr={ort.jahr} verweis={hinweis.verweise[0]} /> : null}
        </p>
        <p className="text-sm text-ink-muted [overflow-wrap:anywhere]">{hinweis.text}</p>
        {hinweis.entscheidung ? (
          <p className="[overflow-wrap:anywhere]">
            „{hinweis.entscheidung.begruendung}“{' '}
            <span className="text-sm text-ink-muted">
              ({hinweis.entscheidung.von ? `${hinweis.entscheidung.von}, ` : ''}
              {formatDate(hinweis.entscheidung.am)})
            </span>
          </p>
        ) : null}
        {children}
      </Card>
    </div>
  )
}
