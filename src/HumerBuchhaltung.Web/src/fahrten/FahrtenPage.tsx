import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useState } from 'react'
import { ApiError } from '../api/client.ts'
import {
  eingabeAus,
  fahrtenJahrQuery,
  streckenQuery,
  useDeleteFahrt,
  useRestoreFahrt,
  useUebernahmeZuruecknehmen,
  useUpdateFahrt,
  type FahrtenJahr,
  type FahrtView,
  type Strecke,
} from '../api/fahrten.ts'
import { errorText } from '../api/queries.ts'
import { stammdatenQuery, type StoredRecord } from '../api/stammdaten.ts'
import { useJahr, useMandantId } from '../app/mandantContext.ts'
import { ruecknahmeKnopf, ruecknahmeSatz, UebernahmeZuruecknehmenDialog } from '../components/UebernahmeZuruecknehmen.tsx'
import { Button, TextButton } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { Stat } from '../ui/Figures.tsx'
import { formatDate, formatDateTime, formatEuro, formatNumber } from '../ui/format.ts'
import { Amount, PageHeader, RowTitle, Section } from '../ui/Layout.tsx'
import { DataTable, type Column } from '../ui/Table.tsx'
import { useToast } from '../ui/Toast.tsx'
import { FahrtDialog } from './FahrtDialog.tsx'
import { FahrtErfassen } from './FahrtErfassen.tsx'
import { werteAus, type FahrtWerte } from './FahrtFelder.tsx'
import { StreckeDialog, StreckenListe } from './Strecken.tsx'
import { fahrtenAnzahl, formatKm, heute, saetzeInWorten, wohin } from './texte.ts'
import { UebernahmeDialog } from './UebernahmeDialog.tsx'

// The Fahrtenliste of a year: business trips with the private car, their Kilometergeld by the rule
// set of the year, and – once a year – the transfer of the sum into the books. Entering a trip is the
// one main action and stands right below the sum, so that a year's worth goes in at one sitting and
// a single trip on the phone takes a few taps. Saved routes are managed on the same page. Every
// figure comes from the server; nothing is calculated here.

type Bearbeiten =
  | { art: 'fahrt'; fahrt: FahrtView }
  | { art: 'strecke'; strecke: Strecke | null }
  | { art: 'uebernahme' }
  | { art: 'mitfahrer' }
  | { art: 'zuruecknehmen' }

export function FahrtenPage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const toast = useToast()
  const [bearbeiten, setBearbeiten] = useState<Bearbeiten | null>(null)
  const [zuletzt, setZuletzt] = useState<string | undefined>(undefined)

  const liste = useQuery(fahrtenJahrQuery(mandantId, jahr))
  const strecken = useQuery(streckenQuery(mandantId))
  const personen = useQuery(stammdatenQuery(mandantId, 'personen'))
  const update = useUpdateFahrt(mandantId)
  const remove = useDeleteFahrt(mandantId)
  const restore = useRestoreFahrt(mandantId)
  const zuruecknehmen = useUebernahmeZuruecknehmen(mandantId)

  const fehlgeschlagen = (error: unknown) => toast({ text: errorText(error, 'Das hat nicht geklappt.') })

  function geaendert(saved: FahrtView, before: FahrtView) {
    setBearbeiten(null)
    setZuletzt(saved.id)
    toast({
      text: `Fahrt am ${formatDate(saved.datum)} geändert.`,
      undo: () => update.mutate({ id: saved.id, eingabe: { ...eingabeAus(before), version: saved.version } }, { onError: fehlgeschlagen }),
    })
  }

  function loeschen(fahrt: FahrtView) {
    remove.mutate(
      { id: fahrt.id, version: fahrt.version },
      {
        onSuccess: (deleted) => {
          setBearbeiten(null)
          toast({
            text: `Fahrt am ${formatDate(deleted.datum)} gelöscht.`,
            undo: () => restore.mutate(deleted, { onSuccess: (back) => setZuletzt(back.id), onError: fehlgeschlagen }),
          })
        },
        onError: fehlgeschlagen,
      },
    )
  }

  function uebernahmeZuruecknehmen(freigeben: boolean, belegnummer: string) {
    zuruecknehmen.mutate(jahr, {
      onSuccess: () => {
        setBearbeiten(null)
        toast({
          text: freigeben
            ? `Jahr ${jahr} wieder frei. Die stornierte Buchung „${belegnummer}“ bleibt mit ihrem Storno stehen.`
            : `Übernahme zurückgenommen. Die Buchung „${belegnummer}“ ist wieder weg, die Fahrten lassen sich ändern.`,
        })
      },
      onError: (error) => {
        setBearbeiten(null)
        fehlgeschlagen(error)
      },
    })
  }

  const kopf = (
    <PageHeader
      title="Fahrten"
      lead="Fahrten mit dem privaten Auto für den Betrieb. Einmal im Jahr geht die Summe als Kilometergeld in die Einnahmen-Ausgaben-Rechnung."
    />
  )

  if (liste.isPending || strecken.isPending || personen.isPending) {
    return (
      <>
        {kopf}
        <Loading className="mt-8">Die Fahrten werden geladen …</Loading>
      </>
    )
  }

  if (liste.isError || strecken.isError || personen.isError) {
    // A year without a rule set is not a fault of the page: the server says which year and why.
    const fehler = liste.error ?? strecken.error ?? personen.error
    const ohneRegelwerk = fehler instanceof ApiError && fehler.status === 422
    return (
      <>
        {kopf}
        <Notice kind={ohneRegelwerk ? 'warning' : 'error'} className="mt-8">
          {ohneRegelwerk ? fehler.message : `Die Fahrten konnten nicht geladen werden. ${errorText(fehler)}`}
        </Notice>
      </>
    )
  }

  const daten = liste.data
  const gesperrt = daten.uebernahme !== null

  return (
    <>
      {kopf}
      <Kilometergeld daten={daten} onMitfahrer={() => setBearbeiten({ art: 'mitfahrer' })} />

      {daten.uebernahme ? (
        <Notice kind="success" className="mt-6">
          Übernommen am {formatDateTime(daten.uebernahme.uebernommenAm)}
          {daten.uebernahme.uebernommenVon ? ` von ${daten.uebernahme.uebernommenVon}` : ''}: Buchung „{daten.uebernahme.belegnummer}“ über{' '}
          {formatEuro(daten.uebernahme.summen.betrag)}
          {daten.uebernahme.buchungsdatum ? ` vom ${formatDate(daten.uebernahme.buchungsdatum)}` : ''}. Die Fahrten {jahr} bleiben, wie sie übernommen wurden.{' '}
          <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: daten.uebernahme.buchungId }}>
            Buchung ansehen
          </Link>
          {daten.uebernahme.ruecknahme === 'Freigeben' ? ' Die Buchung ist storniert.' : null}
          {daten.uebernahme.zuruecknehmbar ? (
            <>
              {' · '}
              <TextButton onClick={() => setBearbeiten({ art: 'zuruecknehmen' })} disabled={zuruecknehmen.isPending}>
                {ruecknahmeKnopf(daten.uebernahme.ruecknahme)}
              </TextButton>
            </>
          ) : (
            ruecknahmeSatz(daten.uebernahme.ruecknahme, daten.uebernahme.belegnummer, null)
          )}
        </Notice>
      ) : (
        <Section title="Fahrt eintragen">
          <FahrtErfassen
            key={`${mandantId}-${jahr}`}
            mandantId={mandantId}
            vorlage={vorlageFuer(daten, strecken.data, personen.data)}
            strecken={strecken.data}
            personen={personen.data}
            zwecke={zweckeAus(daten.fahrten)}
            onSaved={(fahrt) => setZuletzt(fahrt.id)}
          />
        </Section>
      )}

      <Section
        title={`Fahrtenliste ${jahr}`}
        lead={gesperrt ? 'So, wie sie übernommen wurde.' : 'Eine Fahrt öffnen, um sie zu ändern oder zu löschen.'}
      >
        {daten.fahrten.length === 0 ? (
          <EmptyState title={`Für ${jahr} ist noch keine Fahrt eingetragen.`}>Die erste Fahrt kommt im Feld oben herein.</EmptyState>
        ) : (
          <FahrtenTabelle
            daten={daten}
            current={zuletzt}
            onOpen={gesperrt ? undefined : (fahrt) => setBearbeiten({ art: 'fahrt', fahrt })}
          />
        )}
      </Section>

      <Section
        title="Gespeicherte Strecken"
        lead="Strecken, die oft gefahren werden. Beim Eintragen gewählt, füllen sie Kilometer und „hin und zurück“ aus."
        actions={strecken.data.length > 0 ? <Button onClick={() => setBearbeiten({ art: 'strecke', strecke: null })}>Strecke anlegen</Button> : undefined}
      >
        <StreckenListe
          strecken={strecken.data}
          onOpen={(strecke) => setBearbeiten({ art: 'strecke', strecke })}
          onNeu={() => setBearbeiten({ art: 'strecke', strecke: null })}
        />
      </Section>

      {gesperrt ? null : (
        <Section
          title={`Jahresabschluss ${jahr}`}
          lead={`Einmal im Jahr, wenn alle Fahrten eingetragen sind: Das Kilometergeld ${jahr} wird eine Ausgabe in der Buchhaltung. Danach bleiben die Fahrten ${jahr}, wie sie sind.`}
        >
          <Button onClick={() => setBearbeiten({ art: 'uebernahme' })} disabled={daten.fahrten.length === 0} className="max-sm:w-full">
            Kilometergeld {jahr} übernehmen …
          </Button>
          {daten.fahrten.length === 0 ? <p className="mt-2 text-sm text-ink-muted">Ohne Fahrten gibt es nichts zu übernehmen.</p> : null}
        </Section>
      )}

      {bearbeiten?.art === 'fahrt' ? (
        <FahrtDialog
          key={`${bearbeiten.fahrt.id}-${bearbeiten.fahrt.version}`}
          mandantId={mandantId}
          fahrt={bearbeiten.fahrt}
          strecken={strecken.data}
          personen={personen.data}
          zwecke={zweckeAus(daten.fahrten)}
          onSaved={geaendert}
          onDelete={() => loeschen(bearbeiten.fahrt)}
          onClose={() => setBearbeiten(null)}
        />
      ) : null}

      {bearbeiten?.art === 'strecke' ? <StreckeDialog mandantId={mandantId} strecke={bearbeiten.strecke} onClose={() => setBearbeiten(null)} /> : null}

      {bearbeiten?.art === 'uebernahme' ? (
        <UebernahmeDialog
          mandantId={mandantId}
          jahr={daten}
          onDone={() => {
            setBearbeiten(null)
            toast({ text: `Kilometergeld ${jahr} übernommen: ${formatEuro(daten.summen.betrag)} als Ausgabe gebucht.` })
          }}
          onClose={() => setBearbeiten(null)}
        />
      ) : null}

      {bearbeiten?.art === 'mitfahrer' ? <MitfahrerDialog daten={daten} onClose={() => setBearbeiten(null)} /> : null}

      {bearbeiten?.art === 'zuruecknehmen' && daten.uebernahme ? (
        <UebernahmeZuruecknehmenDialog
          ruecknahme={daten.uebernahme.ruecknahme}
          belegnummer={daten.uebernahme.belegnummer}
          danach={`Danach lassen sich die Fahrten ${jahr} wieder ändern und neu übernehmen.`}
          busy={zuruecknehmen.isPending}
          onConfirm={() => uebernahmeZuruecknehmen(daten.uebernahme?.ruecknahme === 'Freigeben', daten.uebernahme?.belegnummer ?? `Fahrtenliste ${jahr}`)}
          onClose={() => setBearbeiten(null)}
        />
      ) : null}
    </>
  )
}

/** The year's Kilometergeld large, with one sentence how it comes about, and the two figures behind it. */
function Kilometergeld({ daten, onMitfahrer }: { daten: FahrtenJahr; onMitfahrer: () => void }) {
  const { summen, saetze, jahr } = daten
  const mitMitfahrern = daten.fahrten.filter((fahrt) => fahrt.mitfahrer > 0).length
  return (
    <>
      <div className="mt-8 grid gap-3 lg:grid-cols-[minmax(0,3fr)_minmax(0,2fr)]">
        <Stat
          size="lg"
          label={`Kilometergeld ${jahr}`}
          amount={summen.betrag}
          sub={`Amtliches Kilometergeld ${jahr} je Fahrt: ${saetzeInWorten(saetze)}. Am Jahresende eine Ausgabe „Reise- und Fahrtspesen“.`}
        />
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-1">
          <Stat size="sm" label="Gefahren" value={formatKm(summen.kmGefahren)} sub={fahrtenAnzahl(summen.anzahl)} />
          <Stat
            size="sm"
            label="Davon für Mitfahrer"
            amount={summen.mitfahrerZuschlag}
            sub={mitMitfahrern === 0 ? 'Keine Fahrt mit Mitfahrern.' : `${fahrtenAnzahl(mitMitfahrern)} mit Mitfahrern`}
            onOpen={mitMitfahrern > 0 ? onMitfahrer : undefined}
            openHint="Fahrten mit Mitfahrern anzeigen"
          />
        </div>
      </div>
      {summen.kmUeberGrenze > 0 ? (
        <Notice kind="warning" className="mt-4">
          Kilometergeld gibt es für höchstens {formatNumber(saetze.maxKmPerJahr)} km im Jahr. {formatKm(summen.kmUeberGrenze)} liegen darüber und zählen nicht; die Liste zeigt,
          welche Fahrten das betrifft.
        </Notice>
      ) : null}
    </>
  )
}

function FahrtenTabelle({ daten, current, onOpen }: { daten: FahrtenJahr; current: string | undefined; onOpen: ((fahrt: FahrtView) => void) | undefined }) {
  const { summen } = daten
  const spalten: Column<FahrtView>[] = [
    {
      key: 'datum',
      header: 'Datum',
      cell: (fahrt) => <span className="whitespace-nowrap tabular-nums">{formatDate(fahrt.datum)}</span>,
      footer: <span className="whitespace-nowrap">{fahrtenAnzahl(summen.anzahl)}</span>,
    },
    {
      key: 'fahrt',
      header: 'Zweck und Strecke',
      cell: (fahrt) => (
        <RowTitle
          title={fahrt.zweck}
          sub={
            <>
              {fahrt.streckeName ?? wohin(fahrt)}, {formatKm(fahrt.kmEinfach)}
              {fahrt.hinUndZurueck ? ' hin und zurück' : ' einfach'}
              {/* On a phone the driver and passengers stand here; the columns are left out. */}
              <span className="sm:hidden">
                {' · '}
                {fahrt.fahrerName}
                {fahrt.mitfahrer > 0 ? ` mit ${fahrt.mitfahrerNamen ?? fahrtenMitfahrer(fahrt.mitfahrer)}` : ''}
              </span>
            </>
          }
        />
      ),
    },
    {
      key: 'km',
      header: 'km',
      align: 'right',
      hideOnPhone: true,
      cell: (fahrt) => (
        <span className="grid">
          <span>{formatNumber(fahrt.kmGefahren)}</span>
          {fahrt.kmAngesetzt < fahrt.kmGefahren ? <span className="text-sm text-warning">{formatNumber(fahrt.kmAngesetzt)} zählen</span> : null}
        </span>
      ),
      footer: formatNumber(summen.kmGefahren),
    },
    {
      key: 'fahrer',
      header: 'Gefahren von',
      hideOnPhone: true,
      cell: (fahrt) => fahrt.fahrerName,
    },
    {
      key: 'mitfahrer',
      header: 'Mitfahrer',
      hideOnPhone: true,
      cell: (fahrt) =>
        fahrt.mitfahrer === 0 ? (
          <span className="text-ink-muted">
            <span aria-hidden="true">–</span>
            <span className="sr-only">niemand</span>
          </span>
        ) : (
          <span className="grid">
            <span className="tabular-nums">{fahrt.mitfahrer}</span>
            {fahrt.mitfahrerNamen ? <span className="text-sm text-ink-muted">{fahrt.mitfahrerNamen}</span> : null}
          </span>
        ),
    },
    {
      key: 'betrag',
      // Short, so that two lines of text and the amount fit beside each other on a phone.
      header: 'Betrag',
      align: 'right',
      cell: (fahrt) => <Amount value={fahrt.betrag} />,
      footer: <Amount value={summen.betrag} />,
    },
  ]

  return (
    <DataTable
      caption={`Fahrtenliste ${daten.jahr}`}
      dense
      columns={spalten}
      rows={daten.fahrten}
      rowKey={(fahrt) => fahrt.id}
      onOpen={onOpen}
      current={current}
    />
  )
}

const fahrtenMitfahrer = (anzahl: number) => (anzahl === 1 ? '1 Mitfahrer' : `${anzahl} Mitfahrern`)

/** The trips behind the passenger surcharge, with their part of it. */
function MitfahrerDialog({ daten, onClose }: { daten: FahrtenJahr; onClose: () => void }) {
  const posten = daten.fahrten.filter((fahrt) => fahrt.mitfahrer > 0)
  return (
    <Dialog
      size="lg"
      title={`Für Mitfahrer ${daten.jahr}`}
      description={`Je Mitfahrer, dessen Fahrt für den Betrieb war, kommen ${formatEuro(daten.saetze.mitfahrerSurchargePerKm)} je Kilometer dazu.`}
      onClose={onClose}
    >
      <DataTable
        caption={`Fahrten mit Mitfahrern ${daten.jahr}`}
        rows={posten}
        rowKey={(fahrt) => fahrt.id}
        columns={[
          { key: 'datum', header: 'Datum', cell: (fahrt) => <span className="whitespace-nowrap tabular-nums">{formatDate(fahrt.datum)}</span> },
          {
            key: 'fahrt',
            header: 'Fahrt',
            cell: (fahrt) => <RowTitle title={fahrt.zweck} sub={`${fahrt.mitfahrerNamen ?? fahrtenMitfahrer(fahrt.mitfahrer)}, ${formatKm(fahrt.kmAngesetzt)}`} />,
            footer: fahrtenAnzahl(posten.length),
          },
          {
            key: 'zuschlag',
            header: 'Zuschlag',
            align: 'right',
            cell: (fahrt) => <Amount value={fahrt.mitfahrerZuschlag} />,
            footer: <Amount value={daten.summen.mitfahrerZuschlag} />,
          },
        ]}
      />
      <DialogActions>
        <Button onClick={onClose}>Schließen</Button>
      </DialogActions>
    </Dialog>
  )
}

/** Purposes used before in the year, the latest first, each once. */
function zweckeAus(fahrten: readonly FahrtView[]): string[] {
  return [...new Set([...fahrten].reverse().map((fahrt) => fahrt.zweck))]
}

/**
 * How the form for the next trip starts: today in the current year, otherwise the day of the last
 * trip of the year; route, kilometres and driver of the last trip, else the first route and person.
 */
function vorlageFuer(daten: FahrtenJahr, strecken: readonly Strecke[], personen: readonly StoredRecord[]): FahrtWerte {
  const letzte = daten.fahrten.at(-1)
  const heuteIso = heute()
  const datum = heuteIso.startsWith(`${daten.jahr}-`) ? heuteIso : (letzte?.datum ?? `${daten.jahr}-01-01`)
  const strecke = strecken.find((entry) => entry.id === letzte?.streckeId) ?? (letzte ? undefined : strecken[0])
  const fahrer = personen.find((person) => person.id === letzte?.fahrerId) ?? personen[0]
  const werte = werteAus(
    letzte && !strecke
      ? { datum, von: letzte.von, nach: letzte.nach, kmEinfach: letzte.kmEinfach, hinUndZurueck: letzte.hinUndZurueck }
      : { datum, streckeId: strecke?.id ?? null, kmEinfach: letzte?.streckeId === strecke?.id ? letzte?.kmEinfach : undefined, hinUndZurueck: letzte?.hinUndZurueck },
    strecken,
  )
  return { ...werte, fahrerId: fahrer?.id ?? '' }
}
