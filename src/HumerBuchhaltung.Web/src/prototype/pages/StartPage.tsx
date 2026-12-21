import { useQuery } from '@tanstack/react-query'
import { Camera, ChevronRight } from 'lucide-react'
import { useState } from 'react'
import { useOffenePunkte, type Frist, type LaufenderZeitraum, type OffenePunkte } from '../../api/offenePunkte.ts'
import { PruefungFehler } from '../../pruefung/PruefungStand.tsx'
import { errorText, mandantQuery } from '../../api/queries.ts'
import { useJahr, useMandantId } from '../../app/mandantContext.ts'
import { AbschlussMoeglich } from '../../jahresabschluss/AbschlussMoeglich.tsx'
import { Button, TextButton } from '../../ui/Button.tsx'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import { Progress, Stat } from '../../ui/Figures.tsx'
import { formatCount, formatDate } from '../../ui/format.ts'
import { Amount, Card, PageHeader, RowButton, RowList, RowTitle, Section } from '../../ui/Layout.tsx'
import { fristKurz, fristZiel, kleinunternehmerFolge, naechsterSchritt, veranlagungAktion, type Schritt } from './start/naechsterSchritt.ts'
import { NaechsterSchrittCard } from './start/NaechsterSchrittCard.tsx'
import { useGeheZu } from './start/ziele.ts'

/**
 * Start of a Mandant: "What is to do?". First the one step that helps most, then the rest of what is
 * open as quiet rows, then where the running period stands. Every number comes from the server and
 * leads to the list behind it; what does not apply to the Mandant (a UVA) does not appear.
 */
export function StartPage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const gehe = useGeheZu()
  const { data: mandant } = useQuery(mandantQuery(mandantId))
  const punkte = useOffenePunkte(mandantId, jahr)

  return (
    <>
      <PageHeader title="Was ist zu tun?" lead={mandant ? `${mandant.name} · Jahr ${jahr}` : `Jahr ${jahr}`} />

      {/* On a phone the camera is at hand: taking a picture of a receipt is the action of this page there. */}
      <Button variant="primary" className="mt-6 w-full sm:hidden" onClick={() => gehe({ seite: 'belegAufnehmen' })}>
        <Camera aria-hidden="true" className="size-5" />
        Beleg aufnehmen
      </Button>

      {punkte.isPending ? (
        <Loading className="mt-8">Was zu erledigen ist, wird zusammengestellt …</Loading>
      ) : punkte.error ? (
        <Notice kind="error" className="mt-8">
          {errorText(punkte.error)}
        </Notice>
      ) : (
        <Inhalt punkte={punkte.data} schritt={naechsterSchritt(punkte.data)} />
      )}
    </>
  )
}

function Inhalt({ punkte, schritt }: { punkte: OffenePunkte; schritt: Schritt }) {
  const naechsteFrist = punkte.fristen[0]
  return (
    <>
      <NaechsterSchrittCard schritt={schritt} />
      <AusserdemOffen punkte={punkte} schritt={schritt} />
      {punkte.laufend?.uva ? <PruefungFehler jahr={punkte.jahr} kennung={punkte.laufend.uva.kennung} /> : null}
      <Grenzen punkte={punkte} schritt={schritt} />
      {punkte.laufend ? (
        <LaufenderZeitraumSection zeitraum={punkte.laufend} frist={naechsteFrist} />
      ) : naechsteFrist ? (
        <Section title="Fristen">
          <div className="grid gap-4 sm:grid-cols-2">
            <FristStat frist={naechsteFrist} />
          </div>
        </Section>
      ) : null}
      {punkte.abschliessbaresJahr ? <AbschlussMoeglich jahr={punkte.abschliessbaresJahr} /> : null}
    </>
  )
}

/** How many missing Buchungen show before „Alle anzeigen“; a past year can miss dozens. */
const fehlendSichtbar = 3

/** Everything else that is open, each row leading to its list. The next step is not repeated here. */
function AusserdemOffen({ punkte, schritt }: { punkte: OffenePunkte; schritt: Schritt }) {
  const gehe = useGeheZu()
  const [alleFehlenden, setAlleFehlenden] = useState(false)

  // The first missing Buchung is the next step already when that step is about missing Buchungen.
  const fehlend = schritt.art === 'Fehlend' ? punkte.fehlend.slice(1) : punkte.fehlend
  const sichtbar = alleFehlenden ? fehlend : fehlend.slice(0, fehlendSichtbar)

  const zeigeEingang = punkte.eingang.anzahl > 0 && schritt.art !== 'Eingang'
  const zeigeBelege = punkte.belege.anzahl > 0 && schritt.art !== 'Belege'
  const zeigeOhneBeleg = punkte.ohneBeleg.anzahl > 0 && schritt.art !== 'OhneBeleg'
  const { rechnungen, entwuerfe, abrechnen } = punkte
  const zeigeAbrechnen = abrechnen.anzahl > 0 && schritt.art !== 'Abrechnen'
  const zeigeRechnungen = rechnungen.anzahl > 0 && schritt.art !== 'Ueberfaellig'
  const zeigeEntwuerfe = entwuerfe.anzahl > 0 && schritt.art !== 'Entwurf'
  const bankzeilen = punkte.bankzeilen && punkte.bankzeilen.anzahl > 0 ? punkte.bankzeilen : null
  const veranlagung = schritt.art === 'Veranlagung' ? null : punkte.veranlagung
  const doppelte = punkte.moeglicheDoppelte ?? 0
  const jahreswechsel = punkte.jahreswechsel ?? 0
  const postfachZuordnen = punkte.postfachZuordnen ?? 0
  if (
    !zeigeEingang &&
    !zeigeBelege &&
    !bankzeilen &&
    doppelte === 0 &&
    jahreswechsel === 0 &&
    postfachZuordnen === 0 &&
    !zeigeOhneBeleg &&
    fehlend.length === 0 &&
    !zeigeAbrechnen &&
    !zeigeRechnungen &&
    !zeigeEntwuerfe &&
    !veranlagung
  ) {
    return null
  }

  return (
    <Section title="Außerdem zu erledigen">
      <RowList>
        {zeigeEingang ? (
          <RowButton onClick={() => gehe({ seite: 'eingang' })}>
            <RowTitle title="Im Eingang" sub="Vorbereitete Buchungen, die auf eine Bestätigung warten" />
            <Anzahl n={punkte.eingang.anzahl} />
          </RowButton>
        ) : null}
        {zeigeBelege ? (
          <RowButton onClick={() => gehe({ seite: 'belege' })}>
            <RowTitle title="Belege zu prüfen" sub="Hochgeladen, aber noch keiner Buchung zugeordnet" />
            <Anzahl n={punkte.belege.anzahl} />
          </RowButton>
        ) : null}
        {postfachZuordnen > 0 ? (
          <RowButton onClick={() => gehe({ seite: 'belege' })}>
            <RowTitle title="Aus dem Postfach zuordnen" sub="Aus dem gemeinsamen Ordner gekommen. Bitte wählen, zu welcher Firma sie gehören, oder „Kein Beleg“." />
            <Anzahl n={postfachZuordnen} />
          </RowButton>
        ) : null}
        {bankzeilen ? (
          <RowButton onClick={() => gehe({ seite: 'bank' })}>
            <RowTitle title="Bankzeilen zu klären" sub="Importiert, aber noch keiner Buchung zugeordnet" />
            <Anzahl n={bankzeilen.anzahl} />
          </RowButton>
        ) : null}
        {doppelte > 0 ? (
          <RowButton onClick={() => gehe({ seite: 'doppelte' })}>
            <RowTitle title="Mögliche Doppelte" sub="Derselbe Geschäftsfall ist wohl zweimal gebucht, etwa aus der Bankzeile und aus dem Beleg. Vergleichen und entscheiden." />
            <Anzahl n={doppelte} />
          </RowButton>
        ) : null}
        {jahreswechsel > 0 ? (
          <RowButton onClick={() => gehe({ seite: 'jahreswechsel' })}>
            <RowTitle
              title={jahreswechsel === 1 ? 'Zahlung rund um den Jahreswechsel' : 'Zahlungen rund um den Jahreswechsel'}
              sub={`${jahreswechsel === 1 ? 'In welchem Jahr zählt sie?' : 'In welchem Jahr zählen sie?'} Regelmäßig wiederkehrend und knapp vor oder nach dem Jahreswechsel bezahlt: dem anderen Jahr zuordnen oder im Jahr der Zahlung lassen.`}
            />
            <Anzahl n={jahreswechsel} />
          </RowButton>
        ) : null}
        {zeigeRechnungen ? (
          <RowButton onClick={() => gehe(rechnungen.ueberfaellig === 1 && rechnungen.anzahl === 1 && rechnungen.aelteste ? { seite: 'rechnung', rechnungId: rechnungen.aelteste.id } : { seite: 'rechnungen', stand: rechnungen.ueberfaellig > 0 ? 'ueberfaellig' : 'offen' })}>
            <RowTitle
              title={rechnungen.ueberfaellig > 0 ? `Offene Rechnungen, ${rechnungen.ueberfaellig} davon überfällig` : 'Offene Rechnungen'}
              sub={
                <>
                  {rechnungen.anzahl === 1 ? 'Über ' : 'Zusammen '}
                  <Amount value={rechnungen.summe} />. Ausgestellt, das Geld ist noch nicht da.
                </>
              }
            />
            <Anzahl n={rechnungen.anzahl} />
          </RowButton>
        ) : null}
        {zeigeAbrechnen ? (
          <RowButton onClick={() => gehe({ seite: 'vermittlung', abrechnen: true })}>
            <RowTitle
              title="Aufträge warten auf die Rechnung"
              sub={
                <>
                  {abrechnen.anzahl === 1 ? null : 'Zusammen '}
                  <Amount value={abrechnen.provision} /> Provision. Abrechnen macht daraus einen Rechnungsentwurf.
                </>
              }
            />
            <Anzahl n={abrechnen.anzahl} />
          </RowButton>
        ) : null}
        {zeigeEntwuerfe ? (
          <RowButton onClick={() => gehe(entwuerfe.einzigerId ? { seite: 'rechnung', rechnungId: entwuerfe.einzigerId } : { seite: 'rechnungen', stand: 'entwurf' })}>
            <RowTitle title="Rechnungsentwürfe" sub="Noch nicht ausgestellt: ohne Nummer und nicht gebucht" />
            <Anzahl n={entwuerfe.anzahl} />
          </RowButton>
        ) : null}
        {veranlagung ? (
          <RowButton onClick={() => gehe(veranlagungAktion(veranlagung).ziel)}>
            <RowTitle
              title={veranlagung.titel}
              sub={
                veranlagung.art === 'LohnzettelFehlt'
                  ? 'Ausgaben sind erfasst, der Lohnzettel noch nicht.'
                  : `Ausfüllhilfe für FinanzOnline${veranlagung.faelligAm ? `, Frist ${formatDate(veranlagung.faelligAm)}` : ''}.`
              }
            />
            <ChevronRight aria-hidden="true" className="size-5 shrink-0 text-ink-faint" />
          </RowButton>
        ) : null}
        {zeigeOhneBeleg ? (
          <RowButton onClick={() => gehe({ seite: 'ohneBeleg' })}>
            <RowTitle
              title="Buchungen ohne Beleg"
              sub={
                <>
                  Zusammen <Amount value={punkte.ohneBeleg.summe} /> brutto. Der Beleg lässt sich nachreichen.
                </>
              }
            />
            <Anzahl n={punkte.ohneBeleg.anzahl} />
          </RowButton>
        ) : null}
        {sichtbar.map((eintrag) => (
          <RowButton key={`${eintrag.vorlageId}/${eintrag.von}`} onClick={() => gehe({ seite: 'vorlage', vorlageId: eintrag.vorlageId, leistungsdatum: eintrag.leistungsdatum })}>
            <RowTitle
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

/**
 * „Grenzen im Blick“: the limits that decide how the business is taxed and insured, one calm line each – the
 * Kleinunternehmer counter of the invoices' service, and the limits of the GSVG exemption (`punkte.gsvg`). Each
 * line says the level, the amounts and what follows, in the server's figures; a line leads to where the figures stand.
 * When a limit is the next step already, its line is not repeated.
 */
function Grenzen({ punkte, schritt }: { punkte: OffenePunkte; schritt: Schritt }) {
  const gehe = useGeheZu()
  const zaehler = schritt.art === 'Kleinunternehmer' ? null : punkte.kleinunternehmer
  // The SVS limit of the server: only with an exemption period in the year, and not repeated when it is the next step.
  const gsvg = schritt.art === 'Sozialversicherung' || !punkte.gsvg?.stufe ? null : punkte.gsvg
  if (!zaehler && !gsvg) return null

  const stufen = { ImRahmen: 'im Rahmen', NaehertSich: 'rückt näher', Ueberschritten: 'überschritten' } as const
  return (
    <Section title="Grenzen im Blick">
      <RowList>
        {zaehler ? (
          <RowButton onClick={() => gehe({ seite: 'rechnungen' })}>
            <RowTitle title={`Kleinunternehmergrenze ${zaehler.jahr}: ${stufen[zaehler.stufe]}`} sub={kleinunternehmerFolge(zaehler)} />
            <ChevronRight aria-hidden="true" className="size-5 shrink-0 text-ink-faint" />
          </RowButton>
        ) : null}
        {gsvg?.stufe ? (
          <RowButton onClick={() => gehe({ seite: 'rechnungen' })}>
            <RowTitle title={`Ausnahme von der Pflichtversicherung ${gsvg.jahr}: ${stufen[gsvg.stufe]}`} sub={gsvg.hinweis} />
            <ChevronRight aria-hidden="true" className="size-5 shrink-0 text-ink-faint" />
          </RowButton>
        ) : null}
      </RowList>
    </Section>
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

/** The quarter a period lies in, as the Buchungsliste names it ("2026-Q4"). */
function quartalVon(von: string): string {
  const monat = Number(von.slice(5, 7))
  return `${von.slice(0, 4)}-Q${Math.floor((monat - 1) / 3) + 1}`
}

/**
 * Where the running period stands: the UVA so far, the next deadline, and what has arrived. Without
 * UVA only the arrivals; with nothing to show the section is left out.
 */
function LaufenderZeitraumSection({ zeitraum, frist }: { zeitraum: LaufenderZeitraum; frist?: Frist }) {
  const gehe = useGeheZu()
  const { uva, vorlagen } = zeitraum
  const jahr = Number(zeitraum.von.slice(0, 4))
  if (!uva && !frist && vorlagen.erwartet === 0) {
    return null
  }

  return (
    <Section title={zeitraum.bezeichnung} lead={`Läuft bis ${formatDate(zeitraum.bis)}. Die Zahlen zeigen, was bisher gebucht ist.`}>
      {uva || frist ? (
        <div className="grid gap-4 sm:grid-cols-2">
          {uva ? (
            uva.ergebnis ? (
              <Stat
                label={`${uva.ergebnis.art} bisher`}
                amount={uva.ergebnis.betrag}
                tone={uva.ergebnis.art === 'Guthaben' ? 'accent' : 'neutral'}
                sub={
                  uva.ergebnis.art === 'Zahllast'
                    ? 'Umsatzsteuer minus Vorsteuer: so viel wäre ans Finanzamt zu zahlen.'
                    : 'Mehr Vorsteuer als Umsatzsteuer: das Finanzamt zahlt zurück.'
                }
                onOpen={() => gehe({ seite: 'uva', zeitraum: uva.kennung, jahr })}
                openHint={`UVA für ${uva.bezeichnung} öffnen`}
              />
            ) : (
              <Stat
                label="UVA bisher"
                value="noch nicht gerechnet"
                sub={`Für ${jahr} gibt es noch kein Regelwerk. Gerechnet wird, sobald die Regeln feststehen.`}
                onOpen={() => gehe({ seite: 'uva', zeitraum: uva.kennung, jahr })}
                openHint={`UVA für ${uva.bezeichnung} öffnen`}
              />
            )
          ) : null}
          {frist ? <FristStat frist={frist} /> : null}
        </div>
      ) : null}

      {vorlagen.erwartet > 0 ? (
        <Card className="mt-4 px-5 py-5">
          <Progress label="Regelmäßige Buchungen" value={vorlagen.da} max={vorlagen.erwartet} valueText={`${vorlagen.da} von ${vorlagen.erwartet} da`} />
          <p className="mt-2 text-sm text-ink-muted">
            Gezählt aus den Vorlagen: was jeden Monat oder jedes Quartal kommt, auch für Monate, die noch laufen. Was im Eingang wartet, zählt schon mit.
          </p>
          <TextButton className="mt-3" onClick={() => gehe({ seite: 'buchungen', zeitraum: quartalVon(zeitraum.von) })}>
            Buchungen des Quartals ansehen
          </TextButton>
        </Card>
      ) : null}
    </Section>
  )
}

/** The next deadline with the days until then; a UVA deadline opens the UVA of its period. */
function FristStat({ frist }: { frist: Frist }) {
  const gehe = useGeheZu()
  const tage = frist.tageBis
  const ziel = fristZiel(frist)
  const sub =
    tage < 0
      ? `${frist.titel} · war am ${formatDate(frist.faelligAm)} fällig, vor ${formatCount(-tage, 'Tag', 'Tagen')}`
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
