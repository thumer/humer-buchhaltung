import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { Fragment, useState } from 'react'
import { belegDateiUrl } from '../api/belege.ts'
import { ApiError } from '../api/client.ts'
import { eingabeAus, lohnzettelJahrQuery, useDeleteLohnzettel, useRestoreLohnzettel, useUpdateLohnzettel, type LohnzettelView } from '../api/lohnzettel.ts'
import { errorText } from '../api/queries.ts'
import { selectableYears, useJahr, useMandantId } from '../app/mandantContext.ts'
import { Button } from '../ui/Button.tsx'
import { EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { Stat } from '../ui/Figures.tsx'
import { formatAmount } from '../ui/format.ts'
import { Amount, PageHeader, RowTitle, Section } from '../ui/Layout.tsx'
import { DataTable, type Column } from '../ui/Table.tsx'
import { useToast } from '../ui/Toast.tsx'
import { LohnzettelDialog, type LohnzettelErgebnis } from './LohnzettelDialog.tsx'
import { artTexte, kennzahlen, kennzahlKurz, lohnzettelAnzahl, summe, tageText, telearbeit, zeitraum } from './texte.ts'

// The Lohnzettel (L 16) of a year: every paying office sends its own to the tax office; here they are
// copied, so that the Veranlagung can calculate and compare. Entering one is the one main action.
// Every figure is shown as entered; the sums below only add them up.

/** What the dialog is open for: a new Lohnzettel (null) or a stored one. */
type Offen = { lohnzettel: LohnzettelView | null }

/** The German sentence of a refusal: for invalid input the first sentence of a field, otherwise the server's. */
function fehlerSatz(error: unknown): string {
  const feld = error instanceof ApiError ? Object.values(error.fieldErrors)[0]?.[0] : undefined
  return feld ?? errorText(error, 'Das hat nicht geklappt.')
}

export function LohnzettelPage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const toast = useToast()
  const [offen, setOffen] = useState<Offen | null>(null)
  const [zuletzt, setZuletzt] = useState<string | undefined>(undefined)

  const liste = useQuery(lohnzettelJahrQuery(mandantId, jahr))
  const update = useUpdateLohnzettel(mandantId)
  const remove = useDeleteLohnzettel(mandantId)
  const restore = useRestoreLohnzettel(mandantId)

  const fehlgeschlagen = (error: unknown) => toast({ text: fehlerSatz(error) })
  const erfassen = () => setOffen({ lohnzettel: null })

  function gespeichert(ergebnis: LohnzettelErgebnis) {
    setOffen(null)
    setZuletzt(ergebnis.lohnzettel.id)
    if (ergebnis.art === 'angelegt') {
      toast({ text: `Lohnzettel von ${ergebnis.lohnzettel.bezugsauszahlendeStelle} gespeichert.` })
      return
    }
    const { lohnzettel, vorher } = ergebnis
    toast({
      text: `Lohnzettel von ${lohnzettel.bezugsauszahlendeStelle} geändert.`,
      undo: () => update.mutate({ id: lohnzettel.id, eingabe: { ...eingabeAus(vorher), version: lohnzettel.version } }, { onError: fehlgeschlagen }),
    })
  }

  function loeschen(lohnzettel: LohnzettelView) {
    remove.mutate(
      { id: lohnzettel.id, version: lohnzettel.version },
      {
        onSuccess: (geloescht) => {
          setOffen(null)
          toast({
            text: `Lohnzettel von ${geloescht.bezugsauszahlendeStelle} gelöscht.`,
            undo: () => restore.mutate(geloescht, { onSuccess: (zurueck) => setZuletzt(zurueck.id), onError: fehlgeschlagen }),
          })
        },
        onError: (error) => {
          // Changed or deleted elsewhere meanwhile: the list shows what is stored now.
          setOffen(null)
          fehlgeschlagen(error)
        },
      },
    )
  }

  const daten = liste.data
  const vorhanden = daten !== undefined && daten.lohnzettel.length > 0

  return (
    <>
      <PageHeader
        title="Lohnzettel"
        lead="Jede Stelle, die Bezüge ausgezahlt hat – Arbeitgeber, Krankenkasse, AMS oder Pensionsversicherung –, übermittelt ihren Lohnzettel selbst ans Finanzamt. Hier wird er abgeschrieben, damit die Veranlagung rechnen und vergleichen kann; gemeldet wird damit nichts."
        actions={
          vorhanden ? (
            <Button variant="primary" onClick={erfassen}>
              Lohnzettel erfassen
            </Button>
          ) : undefined
        }
      />

      {liste.isPending ? (
        <Loading className="mt-8">Die Lohnzettel werden geladen …</Loading>
      ) : liste.isError ? (
        <Notice kind="error" className="mt-8">
          Die Lohnzettel konnten nicht geladen werden. {errorText(liste.error)}
        </Notice>
      ) : !vorhanden ? (
        <Section title={`Lohnzettel ${jahr}`}>
          <EmptyState
            title={`Für ${jahr} ist noch kein Lohnzettel erfasst.`}
            action={
              <Button variant="primary" onClick={erfassen}>
                Lohnzettel erfassen
              </Button>
            }
          >
            Für jede Stelle, die {jahr} etwas ausgezahlt hat, einen Lohnzettel erfassen – auch für Krankengeld oder Arbeitslosengeld.
            <AndereJahre jahr={jahr} jahre={liste.data.jahre} />
          </EmptyState>
        </Section>
      ) : (
        <>
          <Section title={`Lohnzettel ${jahr}`} lead="Einen Lohnzettel öffnen, um ihn zu ändern oder zu löschen.">
            <LohnzettelTabelle mandantId={mandantId} jahr={jahr} lohnzettel={liste.data.lohnzettel} current={zuletzt} onOpen={(lohnzettel) => setOffen({ lohnzettel })} />
          </Section>
          <Summen jahr={jahr} lohnzettel={liste.data.lohnzettel} />
        </>
      )}

      {offen ? (
        <LohnzettelDialog
          key={offen.lohnzettel?.id ?? 'neu'}
          mandantId={mandantId}
          jahr={jahr}
          lohnzettel={offen.lohnzettel}
          onSaved={gespeichert}
          onDelete={loeschen}
          onClose={() => setOffen(null)}
        />
      ) : null}
    </>
  )
}

/** For an empty year: the years that do have Lohnzettel, as links. */
function AndereJahre({ jahr, jahre }: { jahr: number; jahre: readonly number[] }) {
  const mandantId = useMandantId()
  const waehlbar = selectableYears()
  const andere = jahre.filter((andererJahr) => andererJahr !== jahr && waehlbar.includes(andererJahr))
  if (andere.length === 0) return null
  return (
    <span className="mt-2 block">
      Lohnzettel gibt es für{' '}
      {andere.map((andererJahr, index) => (
        <Fragment key={andererJahr}>
          {index === 0 ? '' : index === andere.length - 1 ? ' und ' : ', '}
          <Link to="/m/$mandantId/lohnzettel" params={{ mandantId }} search={{ jahr: andererJahr }}>
            {andererJahr}
          </Link>
        </Fragment>
      ))}
      .
    </span>
  )
}

/** The Lohnzettel of the year. On a phone the period, Kennzahl 245, the days and the Beleg stand under the office. */
function LohnzettelTabelle({
  mandantId,
  jahr,
  lohnzettel,
  current,
  onOpen,
}: {
  mandantId: string
  jahr: number
  lohnzettel: LohnzettelView[]
  current: string | undefined
  onOpen: (lohnzettel: LohnzettelView) => void
}) {
  const begriffe = telearbeit(jahr)
  const beleg = (eintrag: LohnzettelView) =>
    eintrag.belegId ? (
      <a href={belegDateiUrl(mandantId, eintrag.belegId)} target="_blank" rel="noopener" className="[overflow-wrap:anywhere]">
        {eintrag.belegDateiname ?? 'Beleg ansehen'}
      </a>
    ) : null

  const spalten: Column<LohnzettelView>[] = [
    {
      key: 'stelle',
      header: 'Auszahlende Stelle',
      cell: (eintrag) => (
        <RowTitle
          title={eintrag.bezugsauszahlendeStelle}
          sub={
            <>
              {artTexte[eintrag.art]} · {zeitraum(eintrag)}
              <span className="block sm:hidden">
                {kennzahlKurz('steuerpflichtigeBezuege')}: {formatAmount(eintrag.steuerpflichtigeBezuege)} €
                {eintrag.homeofficeTage > 0 ? ` · ${eintrag.homeofficeTage} ${begriffe.tage}` : ''}
              </span>
              {eintrag.belegId ? <span className="block sm:hidden">Beleg: {beleg(eintrag)}</span> : null}
            </>
          }
        />
      ),
    },
    {
      key: 'kz245',
      header: <Kennzahl feld="steuerpflichtigeBezuege" />,
      align: 'right',
      hideOnPhone: true,
      cell: (eintrag) => <Amount value={eintrag.steuerpflichtigeBezuege} />,
    },
    {
      key: 'kz260',
      header: <Kennzahl feld="anrechenbareLohnsteuer" />,
      align: 'right',
      cell: (eintrag) => <Amount value={eintrag.anrechenbareLohnsteuer} />,
    },
    {
      key: 'tage',
      header: begriffe.tage,
      align: 'right',
      hideOnPhone: true,
      cell: (eintrag) =>
        eintrag.homeofficeTage > 0 ? (
          eintrag.homeofficeTage
        ) : (
          <span className="text-ink-muted">
            <span aria-hidden="true">–</span>
            <span className="sr-only">keine</span>
          </span>
        ),
    },
    {
      key: 'beleg',
      header: 'Beleg',
      hideOnPhone: true,
      cell: (eintrag) =>
        beleg(eintrag) ?? (
          <span className="text-ink-muted">
            <span aria-hidden="true">–</span>
            <span className="sr-only">ohne Beleg</span>
          </span>
        ),
    },
  ]

  return <DataTable caption={`Lohnzettel ${jahr}`} columns={spalten} rows={lohnzettel} rowKey={(eintrag) => eintrag.id} onOpen={onOpen} current={current} />
}

/** „KZ 245“ in the heading of a column, with the whole name for a screen reader and on hover. */
function Kennzahl({ feld }: { feld: 'steuerpflichtigeBezuege' | 'anrechenbareLohnsteuer' }) {
  const { name, kennzahl } = kennzahlen[feld]
  return (
    <abbr title={`${name}, Kennzahl ${kennzahl}`} className="no-underline">
      {kennzahlKurz(feld)}
    </abbr>
  )
}

/** The sums of the year over all Lohnzettel, as entered. */
function Summen({ jahr, lohnzettel }: { jahr: number; lohnzettel: readonly LohnzettelView[] }) {
  const anzahl = lohnzettelAnzahl(lohnzettel.length)
  const tage = lohnzettel.reduce((summeTage, eintrag) => summeTage + eintrag.homeofficeTage, 0)
  return (
    <Section title={`Summe ${jahr}`} lead={`Über ${lohnzettel.length === 1 ? 'den Lohnzettel' : `alle ${anzahl}`}, so wie sie erfasst sind.`}>
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <Stat size="sm" label="Bruttobezüge (KZ 210)" amount={summe(lohnzettel.map((eintrag) => eintrag.bruttobezuege))} />
        <Stat size="sm" label="Steuerpflichtig (KZ 245)" amount={summe(lohnzettel.map((eintrag) => eintrag.steuerpflichtigeBezuege))} />
        <Stat size="sm" label="Lohnsteuer (KZ 260)" amount={summe(lohnzettel.map((eintrag) => eintrag.anrechenbareLohnsteuer))} />
        <Stat size="sm" label={telearbeit(jahr).tage} value={tageText(tage)} />
      </div>
    </Section>
  )
}
