import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import { useState, type ComponentProps, type ReactNode } from 'react'
import { ApiError } from '../api/client.ts'
import { einnahmenAusgabenQuery, type AnlagenErgebnis, type EaPosten, type EaZeile, type EinnahmenAusgabenRechnung } from '../api/einnahmenAusgaben.ts'
import { errorText } from '../api/queries.ts'
import { useBereiche } from '../app/bereiche.ts'
import { useJahr, useMandantId } from '../app/mandantContext.ts'
import { JahrAbgeschlossenHinweis } from '../jahresabschluss/JahrAbgeschlossenHinweis.tsx'
import { Button, TextButton } from '../ui/Button.tsx'
import { Disclosure } from '../ui/Disclosure.tsx'
import { EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { Stat } from '../ui/Figures.tsx'
import { formatAmount, formatDate, formatEuro, formatPercent } from '../ui/format.ts'
import { Amount, PageHeader, Row, RowButton, RowList, RowTitle, Section } from '../ui/Layout.tsx'
import { DataTable } from '../ui/Table.tsx'
import { PostenDialog, PostenText } from './PostenDialog.tsx'
import { Jahreswechsel } from './Jahreswechsel.tsx'
import { ausgabenBasis, grundText, postenAnzahl } from './texte.ts'
import { Anteile, VerteilungDialog } from './Verteilung.tsx'

// The Einnahmen-Ausgaben-Rechnung of the chosen year, read only. From top to bottom: the result and
// what each Beteiligter gets of it, what keeps it from being final, the statement as the family's
// sheet has it (Einnahmen, Ausgaben by line, Abschreibung, Ergebnis), the split by plant on demand,
// the purchases that are depreciated instead, and the few terms that need a sentence. Every amount
// comes from the server; every sum opens the items behind it, and each item its Buchung or
// Wirtschaftsgut.

type Ansicht = Omit<ComponentProps<typeof PostenDialog>, 'jahr' | 'onClose'>

export function EinnahmenAusgabenPage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const rechnung = useQuery(einnahmenAusgabenQuery(mandantId, jahr))

  const kopf = (
    <PageHeader
      title="Einnahmen-Ausgaben-Rechnung"
      lead={`Was ${jahr} an Geld hereingekommen und hinausgegangen ist, dazu die Abschreibung: daraus ergibt sich der Gewinn oder Verlust, und wer welchen Anteil daran hat. Hier wird nur ausgewertet; geändert wird in den Buchungen.`}
    />
  )

  if (rechnung.isPending) {
    return (
      <>
        {kopf}
        <Loading className="mt-8">Die Einnahmen-Ausgaben-Rechnung wird gerechnet …</Loading>
      </>
    )
  }

  if (rechnung.isError) {
    // A year without a rule set is not a fault of the page: the server says which year and why.
    const ohneRegelwerk = rechnung.error instanceof ApiError && rechnung.error.status === 422
    return (
      <>
        {kopf}
        <div className="mt-8 grid justify-items-start gap-3">
          <Notice kind={ohneRegelwerk ? 'warning' : 'error'}>
            {ohneRegelwerk ? rechnung.error.message : `Die Einnahmen-Ausgaben-Rechnung konnte nicht geladen werden. ${errorText(rechnung.error)}`}
          </Notice>
          {ohneRegelwerk ? null : <Button onClick={() => void rechnung.refetch()}>Erneut versuchen</Button>}
        </div>
      </>
    )
  }

  return (
    <>
      {kopf}
      <JahrAbgeschlossenHinweis mandantId={mandantId} jahr={jahr} className="mt-6" />
      <Rechnung rechnung={rechnung.data} />
    </>
  )
}

function Rechnung({ rechnung }: { rechnung: EinnahmenAusgabenRechnung }) {
  const mandantId = useMandantId()
  const navigate = useNavigate()
  const [ansicht, setAnsicht] = useState<Ansicht | null>(null)
  const [verteilungOffen, setVerteilungOffen] = useState(false)
  const { jahr } = rechnung
  const alle = rechnung.zeilen.flatMap((zeile) => zeile.posten)
  const leer = alle.length === 0 && rechnung.nichtZugeordnet.length === 0
  const basis = ausgabenBasis(rechnung.vorsteuerabzug)

  function zeigeErgebnis() {
    setAnsicht({
      title: `Ergebnis ${jahr}`,
      description: 'Alle Posten der Rechnung: Einnahmen mit Plus, Ausgaben und Abschreibung mit Minus. Ein Posten öffnet seine Buchung oder sein Wirtschaftsgut.',
      posten: alle,
      summe: rechnung.ergebnis,
      vorzeichen: true,
    })
  }

  return (
    <>
      {rechnung.vollstaendig ? null : (
        <Notice kind="warning" className="mt-8">
          Noch nicht vollständig: {postenAnzahl(rechnung.nichtZugeordnet.length)} {rechnung.nichtZugeordnet.length === 1 ? 'zählt' : 'zählen'} in keiner Zeile der Rechnung {jahr}. Bis das geklärt ist, ist das Ergebnis vorläufig.{' '}
          <a href="#nicht-zugeordnet">Zu den Posten</a>
        </Notice>
      )}

      {leer ? (
        <div className="mt-8">
          <EmptyState title={`${jahr} ist nichts bezahlt und nichts abgeschrieben`}>
            Sobald Einnahmen oder Ausgaben mit einem Tag der Zahlung in {jahr} gebucht sind oder Anlagen abgeschrieben werden, steht hier die Rechnung.
          </EmptyState>
        </div>
      ) : (
        <Stat
          className="mt-8"
          size="lg"
          label={rechnung.ergebnis > 0 ? `Gewinn ${jahr}` : rechnung.ergebnis < 0 ? `Verlust ${jahr}` : `Ergebnis ${jahr}`}
          amount={rechnung.ergebnis}
          tone={rechnung.vollstaendig ? 'neutral' : 'warning'}
          sub={bedeutung(rechnung)}
          onOpen={zeigeErgebnis}
          openHint="Alle Posten anzeigen"
        />
      )}
      <Anteile rechnung={rechnung} onOpen={() => setVerteilungOffen(true)} />

      <NichtZugeordnet rechnung={rechnung} />
      <Offen rechnung={rechnung} onOpen={setAnsicht} />
      <Jahreswechsel rechnung={rechnung} />

      <Section
        title={`Einnahmen-Ausgaben-Rechnung ${jahr}`}
        lead={basis.lead}
      >
        <Gliederung rechnung={rechnung} onOpen={setAnsicht} onErgebnis={zeigeErgebnis} />
        <NachAnlage rechnung={rechnung} onOpen={setAnsicht} />
      </Section>

      {rechnung.anlagenzugaenge.length > 0 ? (
        <Section
          title={`Anschaffungen ${jahr}`}
          lead="Diese Käufe sind keine Ausgabe des Jahres: Die Anlage wird über ihre Nutzungsdauer abgeschrieben, die Abschreibung steht oben. Eine Zeile öffnet das Wirtschaftsgut."
        >
          <DataTable
            caption={`Anschaffungen ${jahr}`}
            dense
            rows={rechnung.anlagenzugaenge}
            rowKey={(posten) => `${posten.buchungId}/${posten.nr}`}
            onOpen={(posten) =>
              posten.wirtschaftsgutId
                ? void navigate({ to: '/m/$mandantId/anlagen', params: { mandantId }, search: { wirtschaftsgut: posten.wirtschaftsgutId } })
                : undefined
            }
            columns={[
              { key: 'datum', header: 'Bezahlt', hideOnPhone: true, cell: (posten) => (posten.datum ? formatDate(posten.datum) : '–') },
              { key: 'posten', header: 'Posten', cell: (posten) => <PostenText posten={posten} jahr={jahr} /> },
              { key: 'betrag', header: basis.spalte, align: 'right', cell: (posten) => <Amount value={posten.betrag} /> },
            ]}
          />
        </Section>
      ) : null}

      {rechnung.nichtAngesetzt.length > 0 ? (
        <Section
          title={`Nicht angesetzt ${jahr}`}
          lead="Bewusst nicht angesetzt, weil ihre Kategorie so markiert ist, etwa die eigene Arbeit der Beteiligten. Sie zählen in keiner Zeile, und die Rechnung ist mit ihnen vollständig; hier stehen sie zur Information."
        >
          <DataTable
            caption={`Nicht angesetzt ${jahr}`}
            dense
            rows={rechnung.nichtAngesetzt}
            rowKey={(entry) => `${entry.posten.buchungId}/${entry.posten.nr}`}
            onOpen={(entry) =>
              entry.posten.buchungId ? void navigate({ to: '/m/$mandantId/buchungen/$buchungId', params: { mandantId, buchungId: entry.posten.buchungId } }) : undefined
            }
            columns={[
              { key: 'datum', header: 'Bezahlt', hideOnPhone: true, cell: (entry) => (entry.posten.datum ? formatDate(entry.posten.datum) : '–') },
              {
                key: 'posten',
                header: 'Posten und Kostenart',
                cell: (entry) => (
                  <span className="grid gap-1">
                    <PostenText posten={entry.posten} jahr={jahr} />
                    <span className="text-sm text-ink-muted">{entry.kostenart}</span>
                  </span>
                ),
              },
              { key: 'betrag', header: 'Betrag', align: 'right', cell: (entry) => <Amount value={entry.posten.betrag} /> },
            ]}
          />
        </Section>
      ) : null}

      <Section title="Begriffe">
        <Begriffe basis={basis.begriff} />
      </Section>

      {ansicht ? <PostenDialog {...ansicht} jahr={jahr} onClose={() => setAnsicht(null)} /> : null}
      {verteilungOffen ? <VerteilungDialog rechnung={rechnung} onClose={() => setVerteilungOffen(false)} /> : null}
    </>
  )
}

function bedeutung({ ergebnis, vollstaendig, summeEinnahmen, summeAusgaben, summeAbschreibung, grundfreibetrag, ergebnisNachGrundfreibetrag }: EinnahmenAusgabenRechnung): string {
  const rechnung = `Einnahmen ${formatAmount(summeEinnahmen)} € minus Ausgaben ${formatAmount(summeAusgaben)} € minus Abschreibung ${formatAmount(summeAbschreibung)} €.`
  const satz =
    ergebnis > 0
      ? `Nach dem Grundfreibetrag von ${formatEuro(grundfreibetrag.betrag)} bleiben ${formatEuro(ergebnisNachGrundfreibetrag)}; die versteuern die Beteiligten, jeder seinen Anteil.`
      : ergebnis < 0
        ? 'Die Ausgaben samt Abschreibung waren höher als die Einnahmen; der Verlust wird ebenso auf die Beteiligten aufgeteilt.'
        : 'Einnahmen und Ausgaben samt Abschreibung gleichen sich aus.'
  return `${rechnung} ${satz}${vollstaendig ? '' : ` Vorläufig: Es fehlen noch Posten, siehe oben.`}`
}

/** Paid, but counted in no line: shown in full, because the result is not final while there are any. */
function NichtZugeordnet({ rechnung }: { rechnung: EinnahmenAusgabenRechnung }) {
  const mandantId = useMandantId()
  const navigate = useNavigate()
  if (rechnung.nichtZugeordnet.length === 0) return null
  const { jahr } = rechnung

  return (
    <section id="nicht-zugeordnet" className="mt-10 scroll-mt-20">
      <h2>Nicht zugeordnet</h2>
      <p className="mt-1 max-w-prose text-ink-muted">
        {jahr} bezahlt, aber in keiner Zeile: Diese Posten fehlen im Ergebnis, bis ihre Kategorie eine Zeile hat.{' '}
        <Link to="/m/$mandantId/stammdaten/$section" params={{ mandantId, section: 'kategorien' }}>
          Zu den Kategorien
        </Link>
      </p>
      <div className="mt-4">
        <DataTable
          caption={`Nicht zugeordnet ${jahr}`}
          dense
          rows={rechnung.nichtZugeordnet}
          rowKey={(entry) => `${entry.posten.buchungId}/${entry.posten.nr}`}
          onOpen={(entry) =>
            entry.posten.buchungId ? void navigate({ to: '/m/$mandantId/buchungen/$buchungId', params: { mandantId, buchungId: entry.posten.buchungId } }) : undefined
          }
          columns={[
            { key: 'datum', header: 'Bezahlt', hideOnPhone: true, cell: (entry) => (entry.posten.datum ? formatDate(entry.posten.datum) : '–') },
            {
              key: 'posten',
              header: 'Posten und was zu tun ist',
              cell: (entry) => (
                <span className="grid gap-1">
                  <PostenText posten={entry.posten} jahr={jahr} />
                  <span className="text-sm text-warning">{grundText(entry.grund, entry.posten, jahr)}</span>
                </span>
              ),
            },
            { key: 'seite', header: 'Art', hideOnPhone: true, cell: (entry) => entry.posten.seite },
            { key: 'betrag', header: 'Betrag', align: 'right', cell: (entry) => <Amount value={entry.posten.betrag} /> },
          ]}
        />
      </div>
    </section>
  )
}

/** What does not count in this year yet: not paid by its end, or not confirmed. */
function Offen({ rechnung, onOpen }: { rechnung: EinnahmenAusgabenRechnung; onOpen: (ansicht: Ansicht) => void }) {
  const { jahr, nichtBezahlt, vorschlaege } = rechnung
  if (nichtBezahlt.length === 0 && vorschlaege.length === 0) return null
  const spaeterBezahlt = nichtBezahlt.filter((posten) => posten.datum !== null).length

  return (
    <div className="mt-6 grid gap-3">
      {nichtBezahlt.length > 0 ? (
        <Notice>
          <strong>Noch nicht bezahlt:</strong> {postenAnzahl(nichtBezahlt.length)} mit Belegdatum bis 31.12.{jahr}
          {spaeterBezahlt > 0 ? `, davon ${spaeterBezahlt} erst danach bezahlt` : ''}. {nichtBezahlt.length === 1 ? 'Er zählt' : 'Sie zählen'} in dem Jahr, in dem
          das Geld fließt.{' '}
          <TextButton
            onClick={() =>
              onOpen({
                title: `Noch nicht bezahlt am 31.12.${jahr}`,
                description: `Diese Einnahmen und Ausgaben zählen nicht ${jahr}, sondern im Jahr der Zahlung; Ausgaben stehen mit Minus. Ein Posten öffnet seine Buchung, dort lässt sich der Tag der Zahlung eintragen.`,
                posten: nichtBezahlt,
                vorzeichen: true,
              })
            }
          >
            Posten anzeigen
          </TextButton>
        </Notice>
      ) : null}
      {vorschlaege.length > 0 ? (
        <Notice>
          <strong>Noch nicht bestätigt:</strong> {postenAnzahl(vorschlaege.length)} {vorschlaege.length === 1 ? 'ist ein Vorschlag' : 'sind Vorschläge'} und{' '}
          {vorschlaege.length === 1 ? 'zählt' : 'zählen'} erst, wenn jemand {vorschlaege.length === 1 ? 'ihn' : 'sie'} bestätigt.{' '}
          <TextButton
            onClick={() =>
              onOpen({
                title: `Vorschläge ${jahr}`,
                description: 'Von einem Import vorbereitet, aber von niemandem bestätigt. Ein Posten öffnet seine Buchung zum Prüfen; Ausgaben stehen mit Minus.',
                posten: vorschlaege,
                vorzeichen: true,
              })
            }
          >
            Posten anzeigen
          </TextButton>
        </Notice>
      ) : null}
    </div>
  )
}

/** The statement as on the sheet: Einnahmen, Ausgaben by line, Abschreibung, Ergebnis. */
function Gliederung({ rechnung, onOpen, onErgebnis }: { rechnung: EinnahmenAusgabenRechnung; onOpen: (ansicht: Ansicht) => void; onErgebnis: () => void }) {
  const { jahr } = rechnung
  // The line „Eigenverbrauch“ is about the household meter of a Standort: without one (a Vermittlung) it cannot apply,
  // so an empty one is not named. With items it always shows.
  const eigenverbrauchMoeglich = useBereiche(useMandantId(), jahr).eigenverbrauch
  const einnahmen = rechnung.zeilen.filter(
    (zeile) => zeile.art === 'Einnahme' && (eigenverbrauchMoeglich || zeile.code !== 'Eigenverbrauch' || zeile.posten.length > 0),
  )
  const ausgaben = rechnung.zeilen.filter((zeile) => zeile.art === 'Ausgabe' && zeile.code !== 'Abschreibung')
  const abschreibung = rechnung.zeilen.find((zeile) => zeile.code === 'Abschreibung')

  function zeigeZeile(zeile: EaZeile) {
    onOpen({
      title: `${zeile.bezeichnung} ${jahr}`,
      description: `${zeile.erklaerung} Ein Posten öffnet ${zeile.code === 'Abschreibung' ? 'sein Wirtschaftsgut oder seine Buchung' : 'seine Buchung'}.`,
      posten: zeile.posten,
      summe: zeile.summe,
      nachAnlage: zeile.nachAnlage,
    })
  }

  function zeigeSeite(title: string, zeilen: EaZeile[], summe: number) {
    onOpen({ title, description: 'Alle Posten dieser Seite. Ein Posten öffnet seine Buchung.', posten: zeilen.flatMap((zeile) => zeile.posten), summe })
  }

  return (
    <div className="grid gap-6">
      <Gruppe
        titel="Einnahmen"
        zeilen={einnahmen}
        onZeile={zeigeZeile}
        summe={{ label: 'Summe Einnahmen', betrag: rechnung.summeEinnahmen, onOpen: () => zeigeSeite(`Einnahmen ${jahr}`, einnahmen, rechnung.summeEinnahmen) }}
      />
      <Gruppe
        titel="Ausgaben"
        zeilen={ausgaben}
        onZeile={zeigeZeile}
        summe={{ label: 'Summe Ausgaben', betrag: rechnung.summeAusgaben, onOpen: () => zeigeSeite(`Ausgaben ${jahr}`, ausgaben, rechnung.summeAusgaben) }}
      />
      {abschreibung ? <Gruppe titel="Abschreibung" zeilen={[abschreibung]} onZeile={zeigeZeile} /> : null}
      <RowList>
        <RowButton onClick={onErgebnis}>
          <RowTitle
            title={rechnung.ergebnis < 0 ? 'Ergebnis (Verlust)' : rechnung.ergebnis > 0 ? 'Ergebnis (Gewinn)' : 'Ergebnis'}
            sub="Einnahmen minus Ausgaben minus Abschreibung"
          />
          <Amount value={rechnung.ergebnis} className="text-xl font-semibold" />
        </RowButton>
        <Row>
          <RowTitle
            title="Abzüglich Grundfreibetrag"
            sub={
              rechnung.grundfreibetrag.betrag > 0
                ? `${formatPercent(rechnung.grundfreibetrag.prozent)} von ${formatEuro(rechnung.grundfreibetrag.bemessungsgrundlage)}${rechnung.ergebnis > rechnung.grundfreibetrag.hoechstBemessungsgrundlage ? ` (höchstens von ${formatEuro(rechnung.grundfreibetrag.hoechstBemessungsgrundlage)} für den ganzen Betrieb)` : ''}`
                : 'Kein Grundfreibetrag ohne Gewinn'
            }
          />
          {/* Shown as a deduction; zero stays zero, never „−0,00“. */}
          <Amount value={rechnung.grundfreibetrag.betrag === 0 ? 0 : -rechnung.grundfreibetrag.betrag} />
        </Row>
        <Row>
          <RowTitle title="Ergebnis nach Grundfreibetrag" sub="Nur der Grundfreibetrag, kein investitionsbedingter Gewinnfreibetrag" />
          <Amount value={rechnung.ergebnisNachGrundfreibetrag} className="text-xl font-semibold" />
        </Row>
      </RowList>
    </div>
  )
}

function Gruppe({
  titel,
  zeilen,
  onZeile,
  summe,
}: {
  titel: string
  zeilen: EaZeile[]
  onZeile: (zeile: EaZeile) => void
  summe?: { label: string; betrag: number; onOpen: () => void }
}) {
  const mitPosten = zeilen.filter((zeile) => zeile.posten.length > 0)
  const ohne = zeilen.filter((zeile) => zeile.posten.length === 0)

  return (
    <div>
      <h3 className="mb-2 text-lg font-semibold">{titel}</h3>
      <RowList>
        {mitPosten.map((zeile) => (
          <RowButton key={zeile.code} onClick={() => onZeile(zeile)}>
            <RowTitle title={zeile.bezeichnung} sub={zeilenText(zeile)} />
            <Amount value={zeile.summe} />
          </RowButton>
        ))}
        {mitPosten.length === 0 ? (
          <Row>
            <span className="text-ink-muted">Keine Posten.</span>
          </Row>
        ) : null}
        {summe ? (
          <RowButton onClick={summe.onOpen}>
            <span className="font-semibold">{summe.label}</span>
            <Amount value={summe.betrag} className="font-semibold" />
          </RowButton>
        ) : null}
      </RowList>
      {ohne.length > 0 && mitPosten.length > 0 ? (
        <p className="mt-2 text-sm text-ink-muted">Ohne Posten: {ohne.map((zeile) => zeile.bezeichnung).join(', ')}.</p>
      ) : null}
    </div>
  )
}

function zeilenText(zeile: EaZeile): ReactNode {
  const hinweise = zeile.posten.filter((posten) => posten.hinweise.length > 0).length
  const teile = [postenAnzahl(zeile.posten.length)]
  if (zeile.nachAnlage.length > 1) teile.push(`auf ${zeile.nachAnlage.length} Anlagen verteilt`)
  return (
    <>
      {teile.join(', ')}
      {hinweise > 0 ? <span className="text-warning"> · {hinweise === 1 ? '1 Hinweis' : `${hinweise} Hinweise`}</span> : null}
    </>
  )
}

/** The result of each plant, on demand: the sheet groups by line, the plants are a second look. */
function NachAnlage({ rechnung, onOpen }: { rechnung: EinnahmenAusgabenRechnung; onOpen: (ansicht: Ansicht) => void }) {
  const [offen, setOffen] = useState(false)
  if (rechnung.nachAnlage.length === 0) return null
  const { jahr } = rechnung
  const name = (anlage: AnlagenErgebnis) => anlage.anlage ?? 'Ohne Anlage'
  const postenVon = (anlage: AnlagenErgebnis): EaPosten[] =>
    rechnung.zeilen.flatMap((zeile) => zeile.posten).filter((posten) => posten.technischeAnlageId === anlage.technischeAnlageId)

  return (
    <div className="mt-6">
      <Disclosure
        label="Nach Anlage aufgeteilt"
        summary={rechnung.nachAnlage.map((anlage) => `${name(anlage)}: ${formatAmount(anlage.ergebnis)} €`).join(' · ')}
        open={offen}
        onOpenChange={setOffen}
      >
        <DataTable
          caption={`Ergebnis ${jahr} nach Anlage`}
          rows={rechnung.nachAnlage}
          rowKey={(anlage) => anlage.technischeAnlageId ?? 'ohne'}
          onOpen={(anlage) =>
            onOpen({
              title: `${name(anlage)} ${jahr}`,
              description:
                anlage.technischeAnlageId === null
                  ? 'Posten, deren Buchung keine Anlage nennt, etwa Versicherung, Bank oder Steuerberatung. Einnahmen mit Plus, Ausgaben und Abschreibung mit Minus.'
                  : 'Einnahmen mit Plus, Ausgaben und Abschreibung mit Minus. Ein Posten öffnet seine Buchung oder sein Wirtschaftsgut.',
              posten: postenVon(anlage),
              summe: anlage.ergebnis,
              vorzeichen: true,
            })
          }
          columns={[
            { key: 'anlage', header: 'Anlage', cell: (anlage) => <span className="[overflow-wrap:anywhere]">{name(anlage)}</span>, footer: 'Summe' },
            { key: 'einnahmen', header: 'Einnahmen', align: 'right', hideOnPhone: true, cell: (anlage) => <Amount value={anlage.einnahmen} />, footer: <Amount value={rechnung.summeEinnahmen} /> },
            { key: 'ausgaben', header: 'Ausgaben', align: 'right', hideOnPhone: true, cell: (anlage) => <Amount value={anlage.ausgaben} />, footer: <Amount value={rechnung.summeAusgaben} /> },
            {
              key: 'abschreibung',
              header: 'Abschreibung',
              align: 'right',
              hideOnPhone: true,
              cell: (anlage) => <Amount value={anlage.abschreibung} />,
              footer: <Amount value={rechnung.summeAbschreibung} />,
            },
            { key: 'ergebnis', header: 'Ergebnis', align: 'right', cell: (anlage) => <Amount value={anlage.ergebnis} />, footer: <Amount value={rechnung.ergebnis} /> },
          ]}
        />
      </Disclosure>
    </div>
  )
}

/** The few words of the statement that need one sentence each. */
function Begriffe({ basis }: { basis: { term: string; text: string } }) {
  return (
    <dl className="grid max-w-4xl gap-x-8 gap-y-4 text-sm sm:grid-cols-2">
      <Begriff term="Zufluss-Abfluss">
        Es zählt der Tag, an dem das Geld fließt, nicht das Datum der Rechnung. Was im Dezember geleistet, aber erst im Jänner bezahlt wird, zählt im neuen Jahr.
      </Begriff>
      <Begriff term="15-Tage-Regel">
        Regelmäßig wiederkehrende Zahlungen (so markierte Kategorien), die innerhalb von 15 Tagen um den Jahreswechsel fließen, dürfen im Jahr zählen, zu dem sie gehören. Die
        Anwendung verschiebt nichts von selbst: Jede solche Zahlung wird oben bewusst zugeordnet.
      </Begriff>
      <Begriff term={basis.term}>{basis.text}</Begriff>
      <Begriff term="Privatanteil">Wird etwas auch privat genutzt, etwa das Handy, zählt nur der betriebliche Teil als Ausgabe.</Begriff>
      <Begriff term="Abschreibung">
        Was eine Anlage kostet, zählt nicht im Jahr des Kaufs, sondern verteilt über die Jahre der Nutzung; der Anteil eines Jahres kommt aus dem Anlagenverzeichnis.
      </Begriff>
      <Begriff term="Storno">Eine stornierte Buchung bleibt stehen; das Storno zählt mit Minus im Jahr, in dem es bezahlt wird.</Begriff>
      <Begriff term="Anteil">
        Das Ergebnis wird nach den Beteiligungen aus den Stammdaten aufgeteilt; ändern sie sich im Jahr, nach Tagen. Die Anteile ergeben zusammen genau das Ergebnis.
      </Begriff>
      <Begriff term="Grundfreibetrag">
        Ein Teil des Gewinns, der ohne Investition steuerfrei bleibt: 15 % des Gewinns, bemessen höchstens von 33.000 € für den ganzen Betrieb. Er wird abgezogen und nach den
        Anteilen am Gewinn aufgeteilt; bei einem Verlust gibt es keinen.
      </Begriff>
      <Begriff term="Geringwertige Wirtschaftsgüter">
        Was höchstens 1.000 € kostet (netto; wer keine Vorsteuer abzieht, mit Umsatzsteuer), zählt im Jahr der Zahlung ganz als Ausgabe. Teureres, das länger genutzt wird, kommt ins Anlagenverzeichnis und wird abgeschrieben.
      </Begriff>
    </dl>
  )
}

function Begriff({ term, children }: { term: string; children: ReactNode }) {
  return (
    <div>
      <dt className="font-semibold">{term}</dt>
      <dd className="mt-0.5 text-ink-muted">{children}</dd>
    </div>
  )
}
