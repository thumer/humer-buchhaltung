import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useState } from 'react'
import { belegDateiUrl } from '../api/belege.ts'
import { ApiError } from '../api/client.ts'
import {
  eigenverbrauchQuery,
  useQuelleWaehlen,
  useUebernahmeZuruecknehmen,
  type EigenverbrauchJahr,
  type Fehlt,
  type Menge,
  type Quelle,
  type Rechnung,
} from '../api/eigenverbrauch.ts'
import { errorText } from '../api/queries.ts'
import { useJahr, useMandantId } from '../app/mandantContext.ts'
import { ruecknahmeKnopf, ruecknahmeSatz, UebernahmeZuruecknehmenDialog } from '../components/UebernahmeZuruecknehmen.tsx'
import { Button, TextButton } from '../ui/Button.tsx'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { SelectField } from '../ui/Field.tsx'
import { Stat } from '../ui/Figures.tsx'
import { formatDate, formatDateTime, formatEuro } from '../ui/format.ts'
import { PageHeader, Section } from '../ui/Layout.tsx'
import { useToast } from '../ui/Toast.tsx'
import { Befunde } from './Befunde.tsx'
import { Einstellungen } from './Einstellungen.tsx'
import { HerleitungDialog, type Herleitung } from './HerleitungDialog.tsx'
import { MengeKarte } from './MengeKarte.tsx'
import { QuelleDialog } from './QuelleDialog.tsx'
import { RechnungDialog, RechnungErfassen, RechnungenTabelle } from './Rechnungen.tsx'
import { befundeFuer, formatCent, formatKwh, mengen } from './texte.ts'
import { UebernahmeDialog } from './UebernahmeDialog.tsx'

// The Eigenverbrauch of a year and site: the value of the PV electricity the household used itself,
// which the business states as income. The result stands first and large once it exists; below it
// the three quantities with their sources, the supplier's invoices for the average price, the
// settings, and – once a year – the transfer into the books. Every figure comes from the server.

type Offen =
  | { art: 'quelle'; menge: Menge; quelle: Quelle | null }
  | { art: 'rechnung'; rechnung: Rechnung }
  | { art: 'uebernahme' }
  | { art: 'herleitung'; was: Herleitung }
  | { art: 'zuruecknehmen' }

const fehltText: Record<Fehlt, string> = {
  Zukauf: 'eine gewählte Quelle für den Zukauf',
  Erzeugung: 'eine gewählte Quelle für die Erzeugung',
  Verkauf: 'eine gewählte Quelle für den Verkauf',
  Rechnungen: 'mindestens eine Rechnung des Stromlieferanten aus dem Jahr',
  VerkaufUeberErzeugung: 'ein Verkauf, der nicht größer ist als die Erzeugung',
  KeinEigenverbrauch: 'ein Eigenverbrauch – Erzeugung und Verkauf sind gleich, es gibt nichts zu übernehmen',
  JahrLaeuftNoch: 'das Ende des Jahres: übernommen wird ab dem 1. Jänner, wenn alle Mengen feststehen',
  Steuerschluessel: 'ein Steuerschlüssel des Jahres für den Eigenverbrauch – in den Einstellungen die Umsatzsteuer neu wählen',
  EigenerWert: 'der eigene Wert je kWh mit seiner Quelle – in den Einstellungen eintragen',
  EigenerWertPruefen: 'die Bestätigung des eigenen Werts je kWh – er ist aus dem Vorjahr vorgeschlagen; in den Einstellungen prüfen',
}

export function EigenverbrauchPage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const toast = useToast()
  const [standortId, setStandortId] = useState<string | undefined>(undefined)
  const [offen, setOffen] = useState<Offen | null>(null)
  const abfrage = useQuery(eigenverbrauchQuery(mandantId, jahr, standortId))
  const waehlen = useQuelleWaehlen(mandantId, standortId)
  const zuruecknehmen = useUebernahmeZuruecknehmen(mandantId, standortId)

  const kopf = (
    <PageHeader
      title="Eigenverbrauch"
      lead="Der Wert des Photovoltaikstroms, den der Haushalt selbst verbraucht hat. Er zählt als Einnahme des Jahres; bewertet wird je kWh – mit einem eigenen Wert oder dem Zukaufspreis der Stromrechnungen."
    />
  )

  if (abfrage.isPending) {
    return (
      <>
        {kopf}
        <Loading className="mt-8">Der Eigenverbrauch wird geladen …</Loading>
      </>
    )
  }

  if (abfrage.isError) {
    const fehler = abfrage.error
    const erklaert = fehler instanceof ApiError && (fehler.status === 422 || fehler.status === 409)
    return (
      <>
        {kopf}
        <Notice kind={erklaert ? 'warning' : 'error'} className="mt-8">
          {erklaert ? fehler.message : `Der Eigenverbrauch konnte nicht geladen werden. ${errorText(fehler)}`}
        </Notice>
      </>
    )
  }

  const daten = abfrage.data
  const b = daten.berechnung
  const gesperrt = daten.uebernahme !== null
  const fehlgeschlagen = (error: unknown) => toast({ text: errorText(error, 'Das hat nicht geklappt.') })

  function quelleWaehlen(menge: Menge, quelle: Quelle) {
    // The button that was pressed is gone once the source is chosen; the quantity keeps the focus.
    waehlen.mutate(
      { ziel: { jahr: daten.jahr, standortId: daten.standortId, version: daten.version }, id: quelle.id },
      { onSuccess: () => requestAnimationFrame(() => document.getElementById(`menge-${menge}`)?.focus()), onError: fehlgeschlagen },
    )
  }

  function uebernahmeZuruecknehmen() {
    const freigeben = daten.uebernahme?.ruecknahme === 'Freigeben'
    const belegnummer = daten.uebernahme?.belegnummer ?? `Eigenverbrauch ${daten.jahr}`
    zuruecknehmen.mutate(
      { jahr: daten.jahr, standortId: daten.standortId },
      {
        onSuccess: () => {
          setOffen(null)
          toast({
            text: freigeben
              ? `Jahr ${daten.jahr} wieder frei. Die stornierte Buchung „${belegnummer}“ bleibt mit ihrem Storno stehen.`
              : `Übernahme zurückgenommen. Die Buchung „${belegnummer}“ ist wieder weg; das PDF bleibt unter den verworfenen Belegen.`,
          })
        },
        onError: (error) => {
          setOffen(null)
          fehlgeschlagen(error)
        },
      },
    )
  }

  return (
    <>
      {kopf}

      {daten.standorte.length > 1 ? (
        <div className="mt-6 max-w-sm">
          <SelectField
            label="Standort"
            hint="Gezählt wird am Standort mit dem Hauszähler."
            value={daten.standortId}
            onChange={(event) => setStandortId(event.target.value)}
          >
            {daten.standorte.map((standort) => (
              <option key={standort.id} value={standort.id}>
                {standort.name}
                {standort.hauszaehler ? ' (Hauszähler)' : ''}
              </option>
            ))}
          </SelectField>
        </div>
      ) : null}

      <ErgebnisBlock daten={daten} onHerleitung={(was) => setOffen({ art: 'herleitung', was })} />

      {daten.uebernahme ? (
        <Notice kind="success" className="mt-6">
          Übernommen am {formatDateTime(daten.uebernahme.uebernommenAm)}
          {daten.uebernahme.uebernommenVon ? ` von ${daten.uebernahme.uebernommenVon}` : ''}: Buchung „{daten.uebernahme.belegnummer}“
          {daten.uebernahme.buchungsdatum ? ` vom ${formatDate(daten.uebernahme.buchungsdatum)}` : ''}. Die Berechnung {daten.jahr} bleibt, wie sie übernommen wurde.{' '}
          <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: daten.uebernahme.buchungId }}>
            Buchung ansehen
          </Link>
          {daten.uebernahme.anhangBelegId ? (
            <>
              {' · '}
              <a href={belegDateiUrl(mandantId, daten.uebernahme.anhangBelegId)} target="_blank" rel="noopener">
                Berechnung als PDF
              </a>
            </>
          ) : null}
          {daten.uebernahme.ruecknahme === 'Freigeben' ? ' Die Buchung ist storniert.' : null}
          {daten.uebernahme.zuruecknehmbar ? (
            <>
              {' · '}
              <TextButton onClick={() => setOffen({ art: 'zuruecknehmen' })} disabled={zuruecknehmen.isPending}>
                {ruecknahmeKnopf(daten.uebernahme.ruecknahme)}
              </TextButton>
            </>
          ) : (
            ruecknahmeSatz(daten.uebernahme.ruecknahme, daten.uebernahme.belegnummer, daten.uebernahme.gemeldetIn)
          )}
        </Notice>
      ) : null}

      <Section
        title="Mengen am Hauszähler"
        lead={`Standort ${daten.standortName}. Für jede Menge zählt die gewählte Quelle; weichen mehrere Quellen voneinander ab, steht der Unterschied daneben.`}
      >
        <div className="grid gap-4 lg:grid-cols-3">
          {mengen.map((menge) => (
            <MengeKarte
              key={menge}
              stand={b.mengen.find((stand) => stand.menge === menge)!}
              befunde={befundeFuer(b.befunde, menge)}
              gesperrt={gesperrt}
              busy={waehlen.isPending}
              onWaehlen={(quelle) => quelleWaehlen(menge, quelle)}
              onOeffnen={(quelle) => setOffen({ art: 'quelle', menge, quelle })}
              onNeu={() => setOffen({ art: 'quelle', menge, quelle: null })}
            />
          ))}
        </div>
        {b.standortverbrauchKwh !== null ? (
          <p className="mt-3 text-sm text-ink-muted">
            Verbrauch am Standort (Zukauf + Erzeugung − Verkauf): <span className="tabular-nums">{formatKwh(b.standortverbrauchKwh)}</span>
          </p>
        ) : null}
      </Section>

      <Section
        title={b.methode === 'EigenerWert' ? `Rechnungen des Stromlieferanten ${daten.jahr} – zum Vergleich` : `Rechnungen des Stromlieferanten ${daten.jahr}`}
        lead={
          b.methode === 'EigenerWert'
            ? 'Bewertet wird mit dem eigenen Wert; Rechnungen sind dafür nicht nötig. Eingetragene zeigen, welchen Zukaufspreis sie ergäben: Energiekosten netto ÷ gekaufte kWh.'
            : 'Aus ihnen kommt der Zukaufspreis: Energiekosten netto ÷ gekaufte kWh, über einen Wechsel des Lieferanten hinweg. Gemeint ist nur der Energiepreis – der Preis je kWh für den Strom selbst, ohne Grundpreis, Netzentgelte und Abgaben.'
        }
      >
        <div className="grid gap-4">
          {gesperrt ? null : <RechnungErfassen key={`${daten.jahr}-${daten.standortId}`} mandantId={mandantId} standortId={standortId} daten={daten} />}
          <RechnungenTabelle daten={daten} onOpen={gesperrt ? undefined : (rechnung) => setOffen({ art: 'rechnung', rechnung })} />
          <Befunde befunde={befundeFuer(b.befunde, 'Rechnungen')} />
        </div>
      </Section>

      <Section title="Bewertung und Einstellungen">
        <Einstellungen key={`${daten.jahr}-${daten.standortId}`} mandantId={mandantId} standortId={standortId} daten={daten} gesperrt={gesperrt} />
      </Section>

      {gesperrt ? null : (
        <Section
          title={`Übernahme ${daten.jahr}`}
          lead={`Einmal im Jahr, wenn alle Zahlen da sind: Der Eigenverbrauch ${daten.jahr} wird eine Einnahme in der Buchhaltung, mit der Berechnung als PDF. Danach bleibt die Berechnung, wie sie ist.`}
        >
          <Button variant="primary" onClick={() => setOffen({ art: 'uebernahme' })} disabled={b.ergebnis === null || b.fehlt.length > 0} className="max-sm:w-full">
            Eigenverbrauch {daten.jahr} übernehmen …
          </Button>
          {b.fehlt.length > 0 ? <p className="mt-2 text-sm text-ink-muted">Dafür fehlt noch {b.fehlt.map((entry) => fehltText[entry]).join(', ')}.</p> : null}
        </Section>
      )}

      {offen?.art === 'quelle' ? (
        <QuelleDialog
          key={offen.quelle?.id ?? offen.menge}
          mandantId={mandantId}
          standortId={standortId}
          daten={daten}
          menge={offen.menge}
          quelle={offen.quelle}
          onClose={() => setOffen(null)}
        />
      ) : null}
      {offen?.art === 'rechnung' ? (
        <RechnungDialog key={offen.rechnung.id} mandantId={mandantId} standortId={standortId} daten={daten} rechnung={offen.rechnung} onClose={() => setOffen(null)} />
      ) : null}
      {offen?.art === 'uebernahme' ? (
        <UebernahmeDialog
          mandantId={mandantId}
          standortId={standortId}
          daten={daten}
          onDone={(jahrDanach) => {
            setOffen(null)
            toast({ text: `Eigenverbrauch ${jahrDanach.jahr} übernommen: ${formatEuro(jahrDanach.berechnung.ergebnis?.betragBrutto ?? 0)} als Einnahme gebucht.` })
          }}
          onClose={() => setOffen(null)}
        />
      ) : null}
      {offen?.art === 'herleitung' ? <HerleitungDialog daten={daten} was={offen.was} onClose={() => setOffen(null)} /> : null}
      {offen?.art === 'zuruecknehmen' && daten.uebernahme ? (
        <UebernahmeZuruecknehmenDialog
          ruecknahme={daten.uebernahme.ruecknahme}
          belegnummer={daten.uebernahme.belegnummer}
          danach={`Danach lässt sich der Eigenverbrauch ${daten.jahr} wieder ändern und neu übernehmen.`}
          busy={zuruecknehmen.isPending}
          onConfirm={uebernahmeZuruecknehmen}
          onClose={() => setOffen(null)}
        />
      ) : null}
    </>
  )
}

/** The result large and first, with one sentence how it comes about; each figure opens where it comes from. */
function ErgebnisBlock({ daten, onHerleitung }: { daten: EigenverbrauchJahr; onHerleitung: (was: Herleitung) => void }) {
  const b = daten.berechnung
  const ergebnis = b.ergebnis
  return (
    <div className="mt-8 grid gap-3">
      <div className="grid gap-3 lg:grid-cols-[minmax(0,3fr)_minmax(0,2fr)]">
        {ergebnis ? (
          <Stat
            size="lg"
            label={`Eigenverbrauch ${daten.jahr}${b.umsatzsteuer === 'Umsatzsteuerpflichtig' ? ', brutto' : ''}`}
            amount={ergebnis.betragBrutto}
            sub={
              `${formatKwh(ergebnis.kwh)} selbst verbraucht × ${formatCent(ergebnis.durchschnittspreis)} je kWh = ${formatEuro(ergebnis.betragNetto)} netto` +
              (b.umsatzsteuer === 'Umsatzsteuerpflichtig' ? ` + ${formatEuro(ergebnis.umsatzsteuer)} Umsatzsteuer.` : ', ohne Umsatzsteuer (gewählte Behandlung, mit dem Steuerberater klären).')
            }
            onOpen={() => onHerleitung('betrag')}
            openHint="Herleitung des Betrags anzeigen"
          />
        ) : (
          <Stat
            size="lg"
            label={`Eigenverbrauch ${daten.jahr}`}
            value={<span className="text-ink-muted">noch offen</span>}
            sub={`Für ein Ergebnis fehlt noch ${b.fehlt.map((entry) => fehltText[entry]).join(', ')}.`}
          />
        )}
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-1">
          <Stat
            size="sm"
            label="Selbst verbraucht"
            value={b.eigenverbrauchKwh !== null ? formatKwh(b.eigenverbrauchKwh) : '–'}
            sub={
              b.eigenverbrauchsanteilProzent !== null
                ? `Erzeugung − Verkauf; ${String(b.eigenverbrauchsanteilProzent).replace('.', ',')} % der Erzeugung`
                : 'Erzeugung − Verkauf (Einspeisung)'
            }
            onOpen={() => onHerleitung('menge')}
            openHint="Herleitung der kWh anzeigen"
          />
          {b.methode === 'EigenerWert' ? (
            <Stat
              size="sm"
              label="Eigener Wert je kWh"
              value={b.eigenerWert ? formatCent(b.eigenerWert.cent / 100) : '–'}
              sub={b.eigenerWert ? `${b.eigenerWert.quelle}${b.eigenerWert.zuPruefen ? ' – aus dem Vorjahr, bitte prüfen' : ''}` : 'Noch nicht eingetragen.'}
              onOpen={() => onHerleitung('preis')}
              openHint="Herleitung des Werts anzeigen"
            />
          ) : (
            <Stat
              size="sm"
              label="Zukaufspreis"
              value={b.preis.gerundet !== null ? formatCent(b.preis.gerundet) : '–'}
              sub={b.preis.exakt !== null ? `Energiepreis der Rechnungen; genau ${formatCent(b.preis.exakt)}` : 'Noch keine Rechnung im Jahr.'}
              onOpen={() => onHerleitung('preis')}
              openHint="Herleitung des Preises anzeigen"
            />
          )}
        </div>
      </div>
      {b.bewertung ? <p className="text-sm text-ink-muted">{b.bewertung}</p> : null}
      <Befunde befunde={befundeFuer(b.befunde, 'Ergebnis')} />
    </div>
  )
}
