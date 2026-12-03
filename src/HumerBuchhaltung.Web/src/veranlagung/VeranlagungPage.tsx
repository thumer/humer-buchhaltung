import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { FileDown, Settings } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { errorText } from '../api/queries.ts'
import { stammdatenQuery } from '../api/stammdaten.ts'
import {
  useCreateVeranlagungStandardkategorien,
  veranlagungPdfHerunterladen,
  veranlagungQuery,
  type StandardkategorienErgebnis,
  type VeranlagungEinreichung,
  type VeranlagungEingereicht,
  type VeranlagungView,
} from '../api/veranlagung.ts'
import { useJahr, useMandantId } from '../app/mandantContext.ts'
import { Button } from '../ui/Button.tsx'
import { Badge, EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { FigureList, Stat } from '../ui/Figures.tsx'
import { formatCount, formatDate, formatDateTime, formatEuro } from '../ui/format.ts'
import { Card, PageHeader, Section } from '../ui/Layout.tsx'
import { DataTable } from '../ui/Table.tsx'
import { useToast } from '../ui/Toast.tsx'
import { abweichungNamen, abweichungWert, kennzahlKurz, kennzahlen, kzText, lohnzettelAnzahl, tageText, telearbeit as telearbeitBegriffe, vortragHerkunft } from './texte.ts'
import { EinreichenDialog, EinstellungenDialog, ZuruecknehmenDialog } from './VeranlagungDialoge.tsx'
import { HinweisVerweis, hinweisBeiZeile, Zeilen } from './Zeilen.tsx'

// The Arbeitnehmerveranlagung of a year as an Ausfüllhilfe for FinanzOnline: where the year stands, what changed since it
// was filed, what to look at, then per line of the L 1 what to enter and why, and the figures behind it (Werbungskosten,
// Lohnzettel, Telearbeit, Mobiliar, Nebeneinkünfte). Every amount is the server's; the page puts them into words and
// leaves out what is empty. The one main action is marking the year as filed; once filed, a Berichtigung or taking it
// back are the quieter ones.

type Offen = { art: 'einreichen' } | { art: 'berichtigen'; einreichung: VeranlagungEinreichung } | { art: 'zuruecknehmen'; einreichung: VeranlagungEinreichung } | { art: 'einstellungen' }

export function VeranlagungPage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const toast = useToast()
  const veranlagung = useQuery(veranlagungQuery(mandantId, jahr))
  const [offen, setOffen] = useState<Offen | null>(null)
  const [pdfLaeuft, setPdfLaeuft] = useState(false)
  const view = veranlagung.data
  const mitRegeln = view?.regelnVorhanden === true

  async function pdf() {
    setPdfLaeuft(true)
    try {
      await veranlagungPdfHerunterladen(mandantId, jahr)
    } catch (error) {
      toast({ text: errorText(error, 'Das PDF konnte nicht erstellt werden.') })
    } finally {
      setPdfLaeuft(false)
    }
  }

  return (
    <>
      <PageHeader
        title={`Arbeitnehmerveranlagung ${jahr}`}
        lead="Ausfüllhilfe für die Erklärung zur Arbeitnehmerveranlagung (L 1) in FinanzOnline: was in welche Kennzahl gehört und warum. Die Anwendung reicht nichts ein; eingetragen und abgeschickt wird in FinanzOnline."
        actions={
          mitRegeln ? (
            <>
              <Button onClick={() => setOffen({ art: 'einstellungen' })}>
                <Settings aria-hidden="true" className="size-5" />
                Einstellungen
              </Button>
              <Button onClick={() => void pdf()} disabled={pdfLaeuft}>
                <FileDown aria-hidden="true" className="size-5" />
                {pdfLaeuft ? 'PDF wird erstellt …' : 'Als PDF'}
              </Button>
            </>
          ) : undefined
        }
      />

      {veranlagung.isPending ? (
        <Loading className="mt-8">Die Veranlagung wird gerechnet …</Loading>
      ) : veranlagung.isError ? (
        <Notice kind="error" className="mt-8">
          {errorText(veranlagung.error, 'Die Veranlagung konnte nicht geladen werden.')}
        </Notice>
      ) : !veranlagung.data.regelnVorhanden ? (
        <OhneRegeln view={veranlagung.data} />
      ) : (
        <Inhalt view={veranlagung.data} onOffen={setOffen} />
      )}

      {offen && view ? (
        offen.art === 'einstellungen' ? (
          <EinstellungenDialog
            mandantId={mandantId}
            view={view}
            onClose={() => setOffen(null)}
            onDone={() => {
              setOffen(null)
              toast({ text: `Einstellungen ${jahr} gespeichert.` })
            }}
          />
        ) : offen.art === 'zuruecknehmen' ? (
          <ZuruecknehmenDialog
            mandantId={mandantId}
            einreichung={offen.einreichung}
            onClose={() => setOffen(null)}
            onDone={(einreichung) => {
              setOffen(null)
              toast({ text: `${einreichung.berichtigtEinreichungId ? 'Berichtigung' : 'Einreichung'} vom ${formatDate(einreichung.eingereichtAm)} zurückgenommen.` })
            }}
          />
        ) : (
          <EinreichenDialog
            mandantId={mandantId}
            jahr={jahr}
            berichtigt={offen.art === 'berichtigen' ? offen.einreichung : null}
            onClose={() => setOffen(null)}
            onDone={(einreichung) => {
              setOffen(null)
              toast({
                text: einreichung.berichtigtEinreichungId
                  ? `Berichtigung vom ${formatDate(einreichung.eingereichtAm)} eingetragen.`
                  : `Veranlagung ${jahr} als eingereicht am ${formatDate(einreichung.eingereichtAm)} markiert.`,
              })
            }}
          />
        )
      ) : null}
    </>
  )
}

/** A year whose rules the application does not know: nothing is calculated, the years it knows are offered. */
function OhneRegeln({ view }: { view: VeranlagungView }) {
  const mandantId = useMandantId()
  return (
    <>
      <Notice kind="warning" className="mt-8">
        Für {view.jahr} kennt die Anwendung die Regeln der Arbeitnehmerveranlagung nicht und rechnet deshalb nichts.
        {view.jahreMitRegeln.length > 0 ? ` Gerechnet werden ${view.jahreMitRegeln.length === 1 ? 'das Jahr' : 'die Jahre'} ${view.jahreMitRegeln.join(', ')}.` : null}
      </Notice>
      {view.jahreMitRegeln.length > 0 ? (
        <ul className="mt-4 flex flex-wrap gap-x-6 gap-y-2">
          {view.jahreMitRegeln.map((jahr) => (
            <li key={jahr}>
              <Link to="/m/$mandantId/veranlagung" params={{ mandantId }} search={{ jahr }}>
                Arbeitnehmerveranlagung {jahr}
              </Link>
            </li>
          ))}
        </ul>
      ) : null}
      {view.nichtBezahlt && view.nichtBezahlt.anzahl > 0 ? (
        <div className="mt-4">
          <NichtBezahlt jahr={view.jahr} anzahl={view.nichtBezahlt.anzahl} summe={view.nichtBezahlt.summe} />
        </div>
      ) : null}
      <Einreichungen view={view} />
    </>
  )
}

function Inhalt({ view, onOffen }: { view: VeranlagungView; onOffen: (offen: Offen) => void }) {
  return (
    <>
      <Stand view={view} onOffen={onOffen} />
      {view.eingereicht && view.eingereicht.abweichungen.length > 0 ? <Abweichungen eingereicht={view.eingereicht} /> : null}
      <Hinweise view={view} />
      <Eintragen view={view} />
      <Werbungskosten view={view} />
      <Lohnzettel view={view} />
      <Telearbeit view={view} />
      <Mobiliar view={view} />
      <Nebeneinkuenfte view={view} />
      <OhneZeile view={view} />
      <Einreichungen view={view} />
    </>
  )
}

/** Where the year stands: open with its deadline and why, or filed, with who entered it when. Holds the actions of the Einreichung. */
function Stand({ view, onOffen }: { view: VeranlagungView; onOffen: (offen: Offen) => void }) {
  const eingereicht = view.eingereicht?.einreichung
  const pflicht = view.pflichtveranlagung
  const notiz = view.einstellungen.notiz

  return (
    <Section title="Stand">
      <Card className="grid gap-5 px-5 py-5 sm:px-6">
        {eingereicht ? (
          <div className="grid gap-1">
            <p className="text-xl font-semibold">
              {eingereicht.berichtigtEinreichungId ? 'Berichtigung eingereicht' : 'Eingereicht'} am {formatDate(eingereicht.eingereichtAm)}
            </p>
            <p className="text-ink-muted">
              Als eingereicht markiert von {eingereicht.eingetragenVon} am {formatDateTime(eingereicht.eingetragenAm)}. Die Zahlen von damals sind festgehalten; was sich seither ändert, steht als
              Abweichung hier.
            </p>
          </div>
        ) : (
          <div className="grid gap-1">
            <p className="text-xl font-semibold">Noch nicht eingereicht</p>
            {pflicht ? (
              <p className="text-ink-muted">
                {pflicht.text} Maßgebliche Frist: <span className="font-semibold text-ink">{formatDate(pflicht.frist)}</span>.
              </p>
            ) : null}
          </div>
        )}

        {!eingereicht && pflicht && pflicht.gruende.length > 0 ? (
          <div>
            <p className="font-semibold">{pflicht.pflicht ? 'Warum eine Veranlagung vorgesehen ist' : 'Zu beachten'}</p>
            <ul className="mt-1 grid list-disc gap-1 pl-5">
              {pflicht.gruende.map((grund) => (
                <li key={grund.grund}>
                  {grund.text} <span className="text-ink-muted">({grund.fundstelle})</span>
                </li>
              ))}
            </ul>
          </div>
        ) : null}

        {notiz ? (
          <p className="max-w-prose [overflow-wrap:anywhere]">
            <span className="font-semibold">Notiz:</span> {notiz}
          </p>
        ) : null}

        <div className="flex flex-wrap gap-2 max-sm:[&>button]:flex-1">
          {eingereicht ? (
            <>
              <Button onClick={() => onOffen({ art: 'berichtigen', einreichung: eingereicht })}>Berichtigung eintragen</Button>
              <Button onClick={() => onOffen({ art: 'zuruecknehmen', einreichung: eingereicht })}>Zurücknehmen</Button>
            </>
          ) : (
            <Button variant="primary" onClick={() => onOffen({ art: 'einreichen' })}>
              Als eingereicht markieren
            </Button>
          )}
        </div>
      </Card>
    </Section>
  )
}

/** What changed since the Einreichung: per line or figure what was filed and what it is now. */
function Abweichungen({ eingereicht }: { eingereicht: VeranlagungEingereicht }) {
  return (
    <Section title="Abweichungen seit der Einreichung">
      <Notice kind="warning">
        Seit der Einreichung am {formatDate(eingereicht.einreichung.eingereichtAm)} hat sich etwas geändert. Stimmen die neuen Zahlen, gehört eine Berichtigung in FinanzOnline; danach hier
        „Berichtigung eintragen“. War die Änderung ein Versehen, sie an ihrer Stelle rückgängig machen.
      </Notice>
      <div className="mt-4">
        <AbweichungenTabelle eingereicht={eingereicht} />
      </div>
    </Section>
  )
}

function AbweichungenTabelle({ eingereicht }: { eingereicht: VeranlagungEingereicht }) {
  return (
      <DataTable
        caption="Abweichungen seit der Einreichung"
        rows={eingereicht.abweichungen}
        rowKey={(abweichung) => `${abweichung.art}-${abweichung.zeile ?? ''}`}
        columns={[
          {
            key: 'bezeichnung',
            header: 'Was',
            cell: (abweichung) => (
              <span className="grid">
                {abweichung.kennzahl ? <span className="text-sm text-ink-muted tabular-nums">{kzText(abweichung.kennzahl)}</span> : null}
                <span className="[overflow-wrap:anywhere]">{abweichung.art === 'Zeile' ? abweichung.bezeichnung : abweichungNamen[abweichung.art]}</span>
              </span>
            ),
          },
          { key: 'eingereicht', header: 'Eingereicht', align: 'right', cell: (abweichung) => <span className="tabular-nums whitespace-nowrap">{abweichungWert(abweichung.art, abweichung.eingereicht)}</span> },
          { key: 'jetzt', header: 'Jetzt', align: 'right', cell: (abweichung) => <span className="font-semibold tabular-nums whitespace-nowrap">{abweichungWert(abweichung.art, abweichung.jetzt)}</span> },
        ]}
      />
  )
}

/**
 * The notes of the server, in its words. What asks to be looked at comes first and stands apart; the rest follows quietly,
 * except the quiet notes about one line, which stand at that line. A note about a Buchung or an Arbeitsmittel leads there;
 * „kein Lohnzettel“ leads to entering one.
 */
function Hinweise({ view }: { view: VeranlagungView }) {
  // The provisional rules of the year are said once, with their details from the rule set.
  const mitVorlaeufig = view.vorlaeufig.length > 0
  const wichtig = view.hinweise.filter((hinweis) => hinweis.schwere !== 'Hinweis')
  const uebrige = view.hinweise.filter((hinweis) => hinweis.schwere === 'Hinweis' && !hinweisBeiZeile(hinweis, view.zeilen))
  const nichtBezahlt = view.nichtBezahlt && view.nichtBezahlt.anzahl > 0 ? view.nichtBezahlt : null
  if (wichtig.length === 0 && uebrige.length === 0 && !mitVorlaeufig && !nichtBezahlt) return null
  const vorlaeufigGesagt = wichtig.some((hinweis) => hinweis.code === 'RegelwerkVorlaeufig')

  return (
    <Section title="Hinweise">
      <div className="grid gap-3">
        {nichtBezahlt ? <NichtBezahlt jahr={view.jahr} anzahl={nichtBezahlt.anzahl} summe={nichtBezahlt.summe} /> : null}
        {[...wichtig.filter((hinweis) => hinweis.schwere === 'Fehler'), ...wichtig.filter((hinweis) => hinweis.schwere === 'BitteAnsehen')].map((hinweis, index) => (
          <Notice key={`${hinweis.code}-${index}`} kind={hinweis.schwere === 'Fehler' ? 'error' : 'warning'}>
            <span className="block font-semibold">Bitte ansehen</span>
            <span className="block">
              {hinweis.text} <HinweisVerweis hinweis={hinweis} />
            </span>
            {hinweis.code === 'RegelwerkVorlaeufig'
              ? view.vorlaeufig.map((text) => (
                  <span key={text} className="mt-1 block">
                    {text}
                  </span>
                ))
              : null}
          </Notice>
        ))}
        {mitVorlaeufig && !vorlaeufigGesagt
          ? view.vorlaeufig.map((text) => (
              <Notice key={text} kind="info">
                {text}
              </Notice>
            ))
          : null}
        {uebrige.length > 0 ? (
          <ul className="grid gap-2">
            {uebrige.map((hinweis, index) => (
              <li key={`${hinweis.code}-${index}`} className="max-w-prose border-l-2 border-line-strong pl-3">
                {hinweis.text} <HinweisVerweis hinweis={hinweis} />
              </li>
            ))}
          </ul>
        ) : null}
      </div>
    </Section>
  )
}

/** „In FinanzOnline eintragen“, and the way to the usual Kategorien while no Kategorie has a line of the L 1. */
function Eintragen({ view }: { view: VeranlagungView }) {
  const mandantId = useMandantId()
  const kategorien = useQuery(stammdatenQuery(mandantId, 'kategorien'))
  const standard = useCreateVeranlagungStandardkategorien(mandantId)
  const [ergebnis, setErgebnis] = useState<StandardkategorienErgebnis | null>(null)
  const ohneZeile = kategorien.data !== undefined && !kategorien.data.some((kategorie) => typeof kategorie.data['veranlagungZeile'] === 'string' && kategorie.data['veranlagungZeile'] !== '')

  return (
    <Section
      title="In FinanzOnline eintragen"
      lead="Je Zeile der L 1 die Kennzahl und der Betrag, der dort hineingehört. Wie er zustande kommt, zeigt die Herleitung darunter."
    >
      <div className="grid gap-6">
        {ergebnis ? <StandardkategorienAngelegt ergebnis={ergebnis} /> : null}
        {ohneZeile ? (
          <EmptyState
            title="Noch keine Kategorie mit einer Zeile der Veranlagung"
            action={
              <Button disabled={standard.isPending} onClick={() => standard.mutate(undefined, { onSuccess: setErgebnis })}>
                {standard.isPending ? 'Wird angelegt …' : 'Standardkategorien anlegen'}
              </Button>
            }
          >
            Eine Ausgabe zählt hier erst, wenn ihre Kategorie sagt, in welche Zeile der L 1 sie gehört. „Standardkategorien anlegen“ legt die üblichen an, etwa Fachliteratur, Fortbildung,
            Kirchenbeitrag und Spenden; was es schon gibt, bleibt, wie es ist.
          </EmptyState>
        ) : null}
        {standard.isError ? <Notice kind="error">{errorText(standard.error, 'Die Kategorien konnten nicht angelegt werden.')}</Notice> : null}
        {view.zeilen.length === 0 ? (
          ohneZeile ? null : (
            <EmptyState title={`${view.jahr} ist noch nichts einzutragen`}>
              Weder eine Buchung mit einer Kategorie, die eine Zeile hat, noch ein Arbeitsmittel mit Zeile. Die Werbungskostenpauschale berücksichtigt das Finanzamt von selbst.
            </EmptyState>
          )
        ) : (
          <Zeilen zeilen={view.zeilen} hinweise={view.hinweise} vorjahr={view.vorjahr} nebeneinkuenfte={view.nebeneinkuenfte} />
        )}
      </div>
    </Section>
  )
}

function StandardkategorienAngelegt({ ergebnis }: { ergebnis: StandardkategorienErgebnis }) {
  const namen = (liste: StandardkategorienErgebnis['angelegt']) => liste.map((kategorie) => kategorie.name).join(', ')
  return (
    <Notice kind="success">
      {ergebnis.angelegt.length > 0
        ? `${formatCount(ergebnis.angelegt.length, 'Kategorie angelegt', 'Kategorien angelegt')}: ${namen(ergebnis.angelegt)}.`
        : 'Es war schon jede Standardkategorie da; angelegt wurde nichts.'}
      {ergebnis.vorhanden.length > 0 ? ` Schon vorhanden: ${namen(ergebnis.vorhanden)}.` : null}
    </Notice>
  )
}

/** The Werbungskosten against the Pauschale, in three figures. */
function Werbungskosten({ view }: { view: VeranlagungView }) {
  const werbungskosten = view.werbungskosten
  if (!werbungskosten || !view.zeilen.some((zeile) => zeile.gruppe === 'Werbungskosten')) return null
  return (
    <Section title="Werbungskosten und Pauschale">
      <div className="grid gap-3 sm:grid-cols-3">
        <Stat
          size="sm"
          label="Auf die Pauschale angerechnet"
          amount={werbungskosten.mitAnrechnung}
          sub={
            werbungskosten.pauschaleAnwendbar
              ? `Die Pauschale von ${formatEuro(werbungskosten.pauschale)} gilt ohnehin; es zählt, was darüber liegt: ${formatEuro(werbungskosten.ueberDerPauschale)}.`
              : 'Ohne Lohnzettel eines aktiven Dienstverhältnisses gibt es keine Pauschale.'
          }
        />
        <Stat size="sm" label="Ohne Anrechnung" amount={werbungskosten.ohneAnrechnung} sub="Etwa Gewerkschaftsbeiträge und Mobiliar: Sie zählen zusätzlich zur Pauschale." />
        <Stat
          size="sm"
          label="Werbungskosten insgesamt"
          amount={werbungskosten.insgesamt}
          sub={
            werbungskosten.telearbeitDifferenz !== 0
              ? `Was zählt, darin ${formatEuro(werbungskosten.telearbeitDifferenz)} Differenz ${telearbeitBegriffe(view.jahr).zurPauschale}, die das Finanzamt selbst berücksichtigt.`
              : 'Was zählt: die Pauschale oder, wenn mehr, das Angerechnete, dazu der Rest.'
          }
        />
      </div>
    </Section>
  )
}

function Lohnzettel({ view }: { view: VeranlagungView }) {
  const mandantId = useMandantId()
  const lohnzettel = view.lohnzettel
  if (!lohnzettel) return null
  const zurListe = (
    <Link to="/m/$mandantId/lohnzettel" params={{ mandantId }}>
      {lohnzettel.anzahl === 0 ? 'Lohnzettel erfassen' : `Lohnzettel ${view.jahr} ansehen`}
    </Link>
  )
  return (
    <Section title="Lohnzettel" lead="Die Lohnzettel übermittelt die auszahlende Stelle selbst; in die L 1 gehören sie nicht. Hier stehen sie zum Vergleich mit FinanzOnline.">
      {lohnzettel.anzahl === 0 ? (
        <EmptyState title={`Für ${view.jahr} ist kein Lohnzettel erfasst`} action={zurListe}>
          Sie stehen in FinanzOnline im Steuerakt des Jahres.
        </EmptyState>
      ) : (
        <>
          <div className="grid gap-3 sm:grid-cols-3">
            <Stat size="sm" label="Lohnzettel" value={lohnzettelAnzahl(lohnzettel.anzahl)} />
            <Stat size="sm" label={`${kennzahlen.steuerpflichtigeBezuege.name} (${kennzahlKurz('steuerpflichtigeBezuege')})`} amount={lohnzettel.steuerpflichtigeBezuege} />
            <Stat size="sm" label={`${kennzahlen.anrechenbareLohnsteuer.name} (${kennzahlKurz('anrechenbareLohnsteuer')})`} amount={lohnzettel.anrechenbareLohnsteuer} />
          </div>
          <p className="mt-3 text-ink-muted">
            {lohnzettel.pendlerpauschale !== 0 || lohnzettel.pendlereuro !== 0
              ? `Pendlerpauschale ${formatEuro(lohnzettel.pendlerpauschale)} und Pendlereuro ${formatEuro(lohnzettel.pendlereuro)} laut Lohnzettel. `
              : null}
            {zurListe}
          </p>
        </>
      )}
    </Section>
  )
}

function Telearbeit({ view }: { view: VeranlagungView }) {
  const telearbeit = view.telearbeit
  if (!telearbeit) return null
  const begriffe = telearbeitBegriffe(view.jahr)
  return (
    <Section title={begriffe.name}>
      <FigureList
        label={begriffe.name}
        items={[
          {
            label: `${begriffe.tage} laut Lohnzettel`,
            // A count, not an amount.
            figure: String(telearbeit.telearbeitstage),
            hint: telearbeit.anrechenbareTage !== telearbeit.telearbeitstage ? `Davon zählen ${tageText(telearbeit.anrechenbareTage)}.` : undefined,
          },
          { label: begriffe.zustehend, figure: telearbeit.pauschale },
          { label: 'Vom Arbeitgeber steuerfrei gezahlt', figure: telearbeit.vomArbeitgeberSteuerfrei },
          ...(telearbeit.differenz !== 0
            ? [{ label: 'Differenz', figure: telearbeit.differenz, hint: 'Berücksichtigt das Finanzamt automatisch als Werbungskosten – nicht eintragen.' }]
            : []),
          ...(telearbeit.zuVielSteuerfrei !== 0
            ? [{ label: 'Zu viel steuerfrei gezahlt', figure: telearbeit.zuVielSteuerfrei, hint: 'Mehr als zusteht: Damit ist die Veranlagung Pflicht.' }]
            : []),
          ...(telearbeit.kuerzungDigitaleArbeitsmittel !== 0
            ? [{ label: 'Kürzung der digitalen Arbeitsmittel', figure: telearbeit.kuerzungDigitaleArbeitsmittel, hint: 'Kürzt das Finanzamt selbst; eingetragen wird ungekürzt.' }]
            : []),
        ]}
      />
    </Section>
  )
}

function Mobiliar({ view }: { view: VeranlagungView }) {
  const mobiliar = view.mobiliar
  if (!mobiliar) return null
  const leer = mobiliar.aufwandDesJahres === 0 && mobiliar.vortragAusVorjahren === 0 && mobiliar.vortragInsFolgejahr === 0 && mobiliar.vortragQuelle !== 'Eingegeben'
  if (leer) return null
  return (
    <Section title="Ergonomisches Mobiliar" lead="Abgezogen wird bis zum Höchstbetrag des Jahres; was darüber liegt, geht ins nächste Jahr.">
      <FigureList
        label="Ergonomisches Mobiliar"
        items={[
          { label: 'Ausgaben des Jahres', figure: mobiliar.aufwandDesJahres },
          { label: 'Vortrag aus Vorjahren', figure: mobiliar.vortragAusVorjahren, hint: `Herkunft: ${vortragHerkunft(mobiliar)}.` },
          {
            label: 'Voraussetzung',
            figure: mobiliar.voraussetzung ? 'erfüllt' : 'nicht erfüllt',
            hint: mobiliar.voraussetzung ? undefined : 'Ohne sie wird nichts abgezogen und alles vorgetragen.',
          },
          {
            label: 'Abgezogen',
            figure: mobiliar.anzusetzen,
            hint: `${formatEuro(mobiliar.vortragVerwendet)} aus dem Vortrag, ${formatEuro(mobiliar.aufwandVerwendet)} aus diesem Jahr.`,
            result: true,
          },
          { label: 'Vortrag ins Folgejahr', figure: mobiliar.vortragInsFolgejahr },
        ]}
      />
    </Section>
  )
}

function Nebeneinkuenfte({ view }: { view: VeranlagungView }) {
  const neben = view.nebeneinkuenfte
  if (!neben || neben.summe === 0) return null
  return (
    <Section title="Nebeneinkünfte">
      <FigureList
        label="Nebeneinkünfte"
        items={[
          { label: 'Nebeneinkünfte ohne Lohnsteuerabzug', figure: neben.summe },
          { label: 'Veranlagungsfreibetrag', figure: neben.freibetrag },
          { label: 'Steuerpflichtig', figure: neben.steuerpflichtig, result: true },
        ]}
      />
      <p className="mt-3 max-w-prose text-ink-muted">
        {neben.erklaerungE1
          ? 'Die Nebeneinkünfte gehören in die Einkommensteuererklärung (Formular E 1), nicht in die L 1.'
          : 'Der Veranlagungsfreibetrag deckt sie; in die L 1 gehören sie nicht.'}
      </p>
    </Section>
  )
}

/** Buchungen of the year with a line but without a Zahlungsdatum: they count in no year until it is entered. */
function NichtBezahlt({ jahr, anzahl, summe }: { jahr: number; anzahl: number; summe: number }) {
  const mandantId = useMandantId()
  return (
    <Notice kind="warning">
      <span className="block font-semibold">Zahlungsdatum fehlt</span>
      <span className="block">
        {anzahl === 1
          ? `1 Buchung aus ${jahr} hat noch kein Zahlungsdatum und zählt deshalb nicht mit (${formatEuro(summe)}).`
          : `${anzahl} Buchungen aus ${jahr} haben noch kein Zahlungsdatum und zählen deshalb nicht mit (${formatEuro(summe)}).`}{' '}
        Bitte das Zahlungsdatum eintragen.{' '}
        <Link to="/m/$mandantId/buchungen" params={{ mandantId }} search={{ jahr }}>
          Buchungen {jahr}
        </Link>
      </span>
    </Notice>
  )
}

function OhneZeile({ view }: { view: VeranlagungView }) {
  const mandantId = useMandantId()
  if (view.ohneZeile.anzahl === 0) return null
  return (
    <Section title="Ohne Zeile">
      <Notice kind="info">
        {formatCount(view.ohneZeile.anzahl, 'Buchung', 'Buchungen')} des Jahres {view.ohneZeile.anzahl === 1 ? 'zählt' : 'zählen'} nicht mit, weil ihre Kategorie keine Zeile hat (zusammen {formatEuro(view.ohneZeile.summe)}). Gehört eine davon in die Veranlagung, der Kategorie eine Zeile geben.{' '}
        <Link to="/m/$mandantId/buchungen" params={{ mandantId }}>
          Buchungen
        </Link>{' '}
        ·{' '}
        <Link to="/m/$mandantId/stammdaten/$section" params={{ mandantId, section: 'kategorien' }}>
          Kategorien
        </Link>
      </Notice>
    </Section>
  )
}

/** Every Einreichung of the year, newest first, once there is more than the one that counts. */
function Einreichungen({ view }: { view: VeranlagungView }) {
  const gueltige = view.einreichungen.filter((einreichung) => einreichung.gueltig).length
  if (view.einreichungen.length <= gueltige) return null
  return (
    <Section title="Frühere Einreichungen" lead="Eine Einreichung wird nie geändert oder gelöscht; zurückgenommen oder berichtigt bleibt sie hier stehen.">
      <ul className="grid gap-3">
        {view.einreichungen.map((einreichung) => (
          <li key={einreichung.id} className="grid gap-1 border-b border-line pb-3">
            <p className="flex flex-wrap items-center gap-2 font-semibold">
              {einreichung.berichtigtEinreichungId ? 'Berichtigung' : 'Einreichung'} vom {formatDate(einreichung.eingereichtAm)}
              {einreichung.gueltig ? <Badge tone="accent">gilt</Badge> : null}
            </p>
            <p className="text-sm text-ink-muted [overflow-wrap:anywhere]">{einreichungStand(einreichung, view.einreichungen)}</p>
          </li>
        ))}
      </ul>
    </Section>
  )
}

function einreichungStand(einreichung: VeranlagungEinreichung, alle: readonly VeranlagungEinreichung[]): ReactNode {
  const teile = [`Markiert von ${einreichung.eingetragenVon} am ${formatDateTime(einreichung.eingetragenAm)}`]
  const ersetzt = alle.find((andere) => andere.id === einreichung.berichtigtEinreichungId)
  if (ersetzt) teile.push(`ersetzt die Einreichung vom ${formatDate(ersetzt.eingereichtAm)}`)
  const berichtigung = alle.find((andere) => andere.berichtigtEinreichungId === einreichung.id && !andere.zurueckgenommenAm)
  if (berichtigung) teile.push(`berichtigt am ${formatDate(berichtigung.eingereichtAm)}`)
  if (einreichung.zurueckgenommenAm) {
    teile.push(
      `zurückgenommen am ${formatDateTime(einreichung.zurueckgenommenAm)}${einreichung.zurueckgenommenVon ? ` von ${einreichung.zurueckgenommenVon}` : ''}${einreichung.zuruecknahmeGrund ? `: „${einreichung.zuruecknahmeGrund}“` : ''}`,
    )
  }
  return `${teile.join(' · ')}.`
}
