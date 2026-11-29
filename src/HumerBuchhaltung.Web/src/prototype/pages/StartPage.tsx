import { useQuery } from '@tanstack/react-query'
import { Camera, ChevronRight } from 'lucide-react'
import { useState, type ComponentProps } from 'react'
import { errorText, mandantQuery } from '../../api/queries.ts'
import { useJahr, useMandantId } from '../../app/mandantContext.ts'
import { Button, TextButton } from '../../ui/Button.tsx'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import { Progress, Stat } from '../../ui/Figures.tsx'
import { formatDate } from '../../ui/format.ts'
import { Amount, Card, PageHeader, RowButton, RowList, RowTitle, Section } from '../../ui/Layout.tsx'
import { offeneVorgaenge, summeEinzelposten, tageBis } from '../calc.ts'
import { PrototypeNotice } from '../components/PrototypeNotice.tsx'
// The day the prototype pretends it is; the store counts open items and deadlines from it as well.
import { heute } from '../fixtures.ts'
import type { Frist, Meldezeitraum, OffenePunkte } from '../model.ts'
import { buchungenQuery, eingangQuery, offenePunkteQuery, uvaQuery, vorlagenQuery } from '../queries.ts'
import { anzahl, fristKurz, fristZiel, naechsterSchritt, type Schritt } from './start/naechsterSchritt.ts'
import { NaechsterSchrittCard } from './start/NaechsterSchrittCard.tsx'
import { quartalStand } from './start/quartalStand.ts'
import { useGeheZu } from './start/ziele.ts'

/**
 * Start of a Mandant in the prototype: "What is to do?". First the one step that helps most,
 * then the rest of what is open as quiet rows, then where the running quarter stands. Every
 * number leads to the list behind it.
 */
export function StartPage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const gehe = useGeheZu()
  const { data: mandant } = useQuery(mandantQuery(mandantId))
  const punkte = useQuery(offenePunkteQuery(mandantId, jahr))
  const { data: aeltesterImEingang } = useQuery({
    ...eingangQuery(mandantId),
    select: (eingang) => offeneVorgaenge(eingang).reduce<string | undefined>((aeltester, vorgang) => (!aeltester || vorgang.eingegangenAm < aeltester ? vorgang.eingegangenAm : aeltester), undefined),
  })

  return (
    <>
      <PrototypeNotice />
      <PageHeader title="Was ist zu tun?" lead={mandant ? `${mandant.name} · Jahr ${jahr}` : `Jahr ${jahr}`} />

      {/* On a phone the camera is at hand: taking a picture of a receipt is the action of this page there. */}
      <Button variant="primary" className="mt-6 w-full sm:hidden" onClick={() => gehe({ seite: 'belegAufnehmen' })}>
        <Camera aria-hidden="true" className="size-5" />
        Beleg aufnehmen
      </Button>

      {punkte.isPending ? (
        <Loading className="mt-8">Offene Punkte werden zusammengestellt …</Loading>
      ) : punkte.error ? (
        <Notice kind="error" className="mt-8">
          {errorText(punkte.error)}
        </Notice>
      ) : (
        <Inhalt punkte={punkte.data} schritt={naechsterSchritt(punkte.data, heute, aeltesterImEingang)} />
      )}
    </>
  )
}

function Inhalt({ punkte, schritt }: { punkte: OffenePunkte; schritt: Schritt }) {
  return (
    <>
      <NaechsterSchrittCard schritt={schritt} />
      <AusserdemOffen punkte={punkte} schritt={schritt} />
      {punkte.laufenderMeldezeitraum ? (
        <LaufendesQuartal zeitraum={punkte.laufenderMeldezeitraum} frist={punkte.naechsteFrist} />
      ) : punkte.naechsteFrist ? (
        <Section title="Fristen">
          <div className="grid gap-4 sm:grid-cols-2">
            <FristStat frist={punkte.naechsteFrist} />
          </div>
        </Section>
      ) : null}
    </>
  )
}

/** How many missing Buchungen show before „Alle anzeigen“; a past year can miss dozens. */
const fehlendSichtbar = 3

/** Everything else that is open, each row leading to its list. The next step is not repeated here. */
function AusserdemOffen({ punkte, schritt }: { punkte: OffenePunkte; schritt: Schritt }) {
  const gehe = useGeheZu()
  const [alleFehlenden, setAlleFehlenden] = useState(false)

  const ohneBelegBuchungen = new Set(punkte.ohneBeleg.map((posten) => posten.buchungId)).size
  // The first missing Buchung is the next step already when that step is about missing Buchungen.
  const fehlend = schritt.art === 'fehlend' ? punkte.fehlend.slice(1) : punkte.fehlend
  const sichtbar = alleFehlenden ? fehlend : fehlend.slice(0, fehlendSichtbar)

  const zeigeEingang = punkte.eingang > 0 && schritt.art !== 'eingang'
  const zeigeBelege = punkte.belegeZuPruefen > 0 && schritt.art !== 'belege'
  const zeigeOhneBeleg = ohneBelegBuchungen > 0 && schritt.art !== 'ohneBeleg'

  if (!zeigeEingang && !zeigeBelege && !zeigeOhneBeleg && fehlend.length === 0) {
    return null
  }

  return (
    <Section title="Außerdem offen">
      <RowList>
        {zeigeEingang ? (
          <RowButton onClick={() => gehe({ seite: 'eingang' })}>
            <ZeilenTitel title="Im Eingang" sub="Vorbereitete Buchungen, die auf eine Bestätigung warten" />
            <Anzahl n={punkte.eingang} />
          </RowButton>
        ) : null}
        {zeigeBelege ? (
          <RowButton onClick={() => gehe({ seite: 'belege' })}>
            <ZeilenTitel title="Belege zu prüfen" sub="Hochgeladen, aber noch keiner Buchung zugeordnet" />
            <Anzahl n={punkte.belegeZuPruefen} />
          </RowButton>
        ) : null}
        {zeigeOhneBeleg ? (
          <RowButton onClick={() => gehe({ seite: 'ohneBeleg' })}>
            <ZeilenTitel
              title="Buchungen ohne Beleg"
              sub={
                <>
                  Zusammen <Amount value={summeEinzelposten(punkte.ohneBeleg)} />. Der Beleg lässt sich nachreichen.
                </>
              }
            />
            <Anzahl n={ohneBelegBuchungen} />
          </RowButton>
        ) : null}
        {sichtbar.map((eintrag) => (
          <RowButton key={`${eintrag.vorlageId}/${eintrag.von}`} onClick={() => gehe({ seite: 'vorlage', vorlageId: eintrag.vorlageId })}>
            <ZeilenTitel
              title={`${eintrag.bezeichnung} fehlt`}
              sub={
                <>
                  {eintrag.zeitraum} · sonst etwa <Amount value={eintrag.erwartetBrutto} />
                </>
              }
            />
            <span className="flex shrink-0 items-center gap-1 font-semibold text-accent">
              Erfassen
              <ChevronRight aria-hidden="true" className="size-5" />
            </span>
          </RowButton>
        ))}
      </RowList>
      {fehlend.length > fehlendSichtbar ? (
        // Stays in place when the list opens, so the focus does not get lost.
        <TextButton className="mt-3" aria-expanded={alleFehlenden} onClick={() => setAlleFehlenden(!alleFehlenden)}>
          {alleFehlenden ? 'Weniger anzeigen' : `Alle ${fehlend.length} fehlenden Buchungen anzeigen`}
        </TextButton>
      ) : null}
    </Section>
  )
}

/** The text of a row; it takes the room, so that the count stays on the right also on a phone. */
function ZeilenTitel(props: ComponentProps<typeof RowTitle>) {
  return (
    <span className="min-w-0 flex-1">
      <RowTitle {...props} />
    </span>
  )
}

/** A count at the end of a row, with the arrow that says the row opens something. */
function Anzahl({ n }: { n: number }) {
  return (
    <span className="flex shrink-0 items-center gap-2">
      <span className="text-xl font-semibold tabular-nums">{n}</span>
      <ChevronRight aria-hidden="true" className="size-5 text-ink-faint" />
    </span>
  )
}

/** Where the running quarter stands: the UVA so far, the next deadline, and what has arrived. */
function LaufendesQuartal({ zeitraum, frist }: { zeitraum: Meldezeitraum; frist?: Frist }) {
  const mandantId = useMandantId()
  const gehe = useGeheZu()
  const uva = useQuery(uvaQuery(mandantId, zeitraum.id))
  const vorlagen = useQuery(vorlagenQuery(mandantId))
  const buchungen = useQuery(buchungenQuery(mandantId, zeitraum.jahr))
  const eingang = useQuery(eingangQuery(mandantId))
  const stand = vorlagen.data && buchungen.data && eingang.data ? quartalStand(zeitraum, vorlagen.data, buchungen.data, eingang.data) : undefined

  return (
    <Section title={zeitraum.bezeichnung} lead={`Läuft bis ${formatDate(zeitraum.bis)}. Die Zahlen zeigen, was bisher gebucht ist.`}>
      <div className="grid gap-4 sm:grid-cols-2">
        {uva.isPending ? (
          <Card className="px-5 py-4">
            <Loading>Die UVA wird berechnet …</Loading>
          </Card>
        ) : uva.error ? (
          <Notice kind="error">{errorText(uva.error)}</Notice>
        ) : (
          <Stat
            label={`${uva.data.ergebnis.art} bisher`}
            amount={uva.data.ergebnis.betrag}
            tone={uva.data.ergebnis.art === 'Guthaben' ? 'accent' : 'neutral'}
            sub={
              uva.data.ergebnis.art === 'Zahllast'
                ? 'Umsatzsteuer minus Vorsteuer: so viel wäre ans Finanzamt zu zahlen.'
                : 'Mehr Vorsteuer als Umsatzsteuer: das Finanzamt zahlt zurück.'
            }
            onOpen={() => gehe({ seite: 'uva', zeitraum: zeitraum.id })}
            openHint={`UVA für das ${zeitraum.bezeichnung} öffnen`}
          />
        )}
        {frist ? <FristStat frist={frist} /> : null}
      </div>

      {stand && stand.erwartet > 0 ? (
        <Card className="mt-4 px-5 py-5">
          <Progress label="Regelmäßige Buchungen" value={stand.da} max={stand.erwartet} valueText={`${stand.da} von ${stand.erwartet} da`} />
          <p className="mt-2 text-sm text-ink-muted">
            Gezählt aus den Vorlagen: was jeden Monat oder jedes Quartal kommt, auch für Monate, die noch laufen. Was im Eingang wartet, zählt schon mit.
          </p>
        </Card>
      ) : null}
    </Section>
  )
}

/** The next deadline with the days until then; a UVA deadline opens the UVA of its period. */
function FristStat({ frist }: { frist: Frist }) {
  const gehe = useGeheZu()
  const tage = tageBis(frist.faelligAm, heute)
  const ziel = fristZiel(frist)
  const sub =
    tage < 0
      ? `${frist.titel} · war am ${formatDate(frist.faelligAm)} fällig, vor ${anzahl(-tage, 'Tag', 'Tagen')}`
      : `${frist.titel} · bis ${formatDate(frist.faelligAm)}`

  return (
    <Stat
      label="Nächste Frist"
      value={fristKurz(tage)}
      sub={sub}
      tone={tage < 0 ? 'danger' : tage <= 14 ? 'warning' : 'neutral'}
      onOpen={ziel ? () => gehe(ziel) : undefined}
      openHint={ziel ? `${frist.titel} öffnen` : undefined}
    />
  )
}
