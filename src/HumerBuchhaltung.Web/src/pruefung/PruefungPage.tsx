import { useQuery } from '@tanstack/react-query'
import { getRouteApi } from '@tanstack/react-router'
import { CircleCheck, RefreshCw } from 'lucide-react'
import { useState } from 'react'
import { pruefungQuery, useEntscheidungZuruecknehmen, type Pruefhinweis, type Pruefung, type PruefSchwere } from '../api/pruefung.ts'
import { errorText } from '../api/queries.ts'
import { useJahr, useMandantId } from '../app/mandantContext.ts'
import { Button, buttonLook, TextButton } from '../ui/Button.tsx'
import { Disclosure } from '../ui/Disclosure.tsx'
import { Badge, Loading, Notice } from '../ui/Feedback.tsx'
import { formatCount, formatDate, formatDateTime } from '../ui/format.ts'
import { Card, PageHeader, Section } from '../ui/Layout.tsx'
import { Segmented } from '../ui/Segmented.tsx'
import { useToast } from '../ui/Toast.tsx'
import { EntscheidenDialog } from './EntscheidenDialog.tsx'
import { schwereLead, schwereReihenfolge, schwereTitel, schwereTon, zahlenText } from './texte.ts'
import { VerweisLink } from './VerweisLink.tsx'

const route = getRouteApi('/m/$mandantId/pruefung')

/** How many hints of one rule show before „Alle anzeigen“. */
const sichtbarJeRegel = 3

/**
 * The Prüfung of a year or of one Voranmeldungszeitraum: on top, calmly, where it stands; below, the open hints by severity,
 * grouped by rule, each with its sentence, the records it is about and „Bewusst so …“; at the end, folded, what was decided.
 * Opening the page runs the Prüfung; nothing here changes a Buchung.
 */
export function PruefungPage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const navigate = route.useNavigate()
  const { zeitraum } = route.useSearch()
  const lauf = useQuery(pruefungQuery(mandantId, jahr, zeitraum))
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
          mandantId={mandantId}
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
  mandantId,
  pruefung,
  onEntscheiden,
  onZurueckgenommen,
}: {
  mandantId: string
  pruefung: Pruefung
  onEntscheiden: (hinweise: readonly Pruefhinweis[]) => void
  onZurueckgenommen: () => void
}) {
  const sauber = pruefung.offen.length === 0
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
          {pruefung.vorherigerLauf ? ` · zuletzt geprüft ${formatDateTime(pruefung.vorherigerLauf.am)}${pruefung.vorherigerLauf.von ? ` von ${pruefung.vorherigerLauf.von}` : ''}` : ''}
        </p>
        {!pruefung.regelwerk ? (
          <Notice kind="warning" className="mt-4">
            Für {pruefung.jahr} gibt es noch kein Regelwerk; Steuersätze und Grenzen dieses Jahres werden deshalb nicht geprüft.
          </Notice>
        ) : null}
      </Card>

      {schwereReihenfolge.map((schwere) => {
        const hinweise = pruefung.offen.filter((hinweis) => hinweis.schwere === schwere)
        return hinweise.length === 0 ? null : (
          <Schwere key={schwere} mandantId={mandantId} jahr={pruefung.jahr} schwere={schwere} hinweise={hinweise} onEntscheiden={onEntscheiden} />
        )
      })}

      {pruefung.entschieden.length > 0 ? (
        <Entschieden mandantId={mandantId} jahr={pruefung.jahr} hinweise={pruefung.entschieden} onZurueckgenommen={onZurueckgenommen} />
      ) : null}
    </>
  )
}

/** The open hints of one severity, grouped by rule in the order the server sends them. */
function Schwere({
  mandantId,
  jahr,
  schwere,
  hinweise,
  onEntscheiden,
}: {
  mandantId: string
  jahr: number
  schwere: PruefSchwere
  hinweise: readonly Pruefhinweis[]
  onEntscheiden: (hinweise: readonly Pruefhinweis[]) => void
}) {
  const gruppen = new Map<string, Pruefhinweis[]>()
  hinweise.forEach((hinweis) => gruppen.set(hinweis.regel, [...(gruppen.get(hinweis.regel) ?? []), hinweis]))

  return (
    <Section title={`${schwereTitel[schwere]} (${hinweise.length})`} lead={schwereLead[schwere]}>
      <div className="grid gap-6">
        {[...gruppen.values()].map((gruppe) => (
          <Regelgruppe key={gruppe[0]!.regel} mandantId={mandantId} jahr={jahr} hinweise={gruppe} onEntscheiden={onEntscheiden} />
        ))}
      </div>
    </Section>
  )
}

function Regelgruppe({
  mandantId,
  jahr,
  hinweise,
  onEntscheiden,
}: {
  mandantId: string
  jahr: number
  hinweise: readonly Pruefhinweis[]
  onEntscheiden: (hinweise: readonly Pruefhinweis[]) => void
}) {
  const [alle, setAlle] = useState(false)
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
            <HinweisKarte mandantId={mandantId} jahr={jahr} hinweis={hinweis} onEntscheiden={() => onEntscheiden([hinweis])} />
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

function HinweisKarte({ mandantId, jahr, hinweis, onEntscheiden }: { mandantId: string; jahr: number; hinweis: Pruefhinweis; onEntscheiden: () => void }) {
  const [hauptVerweis, ...weitere] = hinweis.verweise
  return (
    <Card className="grid gap-3 p-4">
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
      <div className="flex flex-wrap gap-2 max-sm:[&>*]:flex-1">
        {hauptVerweis ? (
          <VerweisLink mandantId={mandantId} jahr={jahr} verweis={hauptVerweis} className={buttonLook({ size: 'sm' })}>
            Zum Vorgang
            <span className="sr-only">: {hauptVerweis.bezeichnung}</span>
          </VerweisLink>
        ) : null}
        <Button size="sm" variant="ghost" onClick={onEntscheiden}>
          Bewusst so …
        </Button>
      </div>
    </Card>
  )
}

/** What was decided „bewusst so“, folded away; each decision can be taken back. */
function Entschieden({
  mandantId,
  jahr,
  hinweise,
  onZurueckgenommen,
}: {
  mandantId: string
  jahr: number
  hinweise: readonly Pruefhinweis[]
  onZurueckgenommen: () => void
}) {
  const [offen, setOffen] = useState(false)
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
              <Card className="grid gap-2 p-4">
                <p className="flex flex-wrap items-center gap-2">
                  <Badge>{hinweis.titel}</Badge>
                  {hinweis.verweise[0] ? <VerweisLink mandantId={mandantId} jahr={jahr} verweis={hinweis.verweise[0]} /> : null}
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
              </Card>
            </li>
          ))}
        </ul>
      </Disclosure>
    </section>
  )
}
