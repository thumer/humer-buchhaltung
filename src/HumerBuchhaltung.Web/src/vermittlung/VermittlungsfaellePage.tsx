import { useQuery } from '@tanstack/react-query'
import { getRouteApi } from '@tanstack/react-router'
import { useState } from 'react'
import { errorText } from '../api/queries.ts'
import { stammdatenQuery, type StoredRecord } from '../api/stammdaten.ts'
import { useOffenePunkte } from '../api/offenePunkte.ts'
import {
  useRestoreVermittlungsfall,
  vermittlungsfaelleQuery,
  vermittlungsfaelleSummenQuery,
  wartetAufRechnung,
  type VermittlungsfaelleSummen,
  type VermittlungsfallStatus,
  type VermittlungsfallView,
} from '../api/vermittlungsfaelle.ts'
import { useJahr, useMandantId } from '../app/mandantContext.ts'
import { Button } from '../ui/Button.tsx'
import { cx } from '../ui/cx.ts'
import { Badge, EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { Stat } from '../ui/Figures.tsx'
import { TextField } from '../ui/Field.tsx'
import { formatEuro, formatNumber } from '../ui/format.ts'
import { Amount, Card, PageHeader, RowTitle, Section, Toolbar } from '../ui/Layout.tsx'
import { Segmented } from '../ui/Segmented.tsx'
import { DataTable, type Column } from '../ui/Table.tsx'
import { useToast } from '../ui/Toast.tsx'
import { AbrechnenDialog } from './AbrechnenDialog.tsx'
import { FallDialog, type FallErgebnis } from './FallDialog.tsx'
import { GutschriftDialog } from './GutschriftDialog.tsx'
import { useZurRechnung } from './RechnungLink.tsx'
import { faelleAnzahl, passtZurSuche, standText, statusText, statusTon } from './texte.ts'

// The Vermittlungsfälle of a Mandant: the orders end customers placed with an installer after being advised, each with
// the commission for it. On top the figures that matter – orders not invoiced yet (money waiting), invoiced but not paid,
// and, only while older cases are still „Beraten“, those – then „Abrechnen“ for the orders, then the list. Every amount,
// each sum included, comes from the server.

const route = getRouteApi('/m/$mandantId/vermittlungsfaelle')

type Bearbeiten = { art: 'fall'; fall: VermittlungsfallView | null } | { art: 'abrechnen' } | { art: 'gutschrift'; faelle: VermittlungsfallView[] }

type Filter = VermittlungsfallStatus | 'Alle'

export function VermittlungsfaellePage() {
  const mandantId = useMandantId()
  const suche = route.useSearch()
  const navigate = route.useNavigate()
  const toast = useToast()
  const zurRechnung = useZurRechnung()
  const [bearbeiten, setBearbeiten] = useState<Bearbeiten | null>(suche.abrechnen ? { art: 'abrechnen' } : null)
  const [text, setText] = useState('')
  const [zuletzt, setZuletzt] = useState<string | undefined>(undefined)

  const liste = useQuery(vermittlungsfaelleQuery(mandantId))
  const summen = useQuery(vermittlungsfaelleSummenQuery(mandantId))
  // The commission of the orders waiting for their invoice, as the start page has it from the server.
  const wartendSumme = useOffenePunkte(mandantId, useJahr()).data?.abrechnen
  const partner = useQuery(stammdatenQuery(mandantId, 'geschaeftspartner'))
  const restore = useRestoreVermittlungsfall(mandantId)

  const filter: Filter = suche.status ?? 'Alle'
  const setFilter = (status: Filter) =>
    void navigate({
      search: (vorher) => ({
        ...vorher,
        status: status === 'Alle' ? undefined : status,
      }),
      replace: true,
    })

  function schliessen() {
    setBearbeiten(null)
    // The way in from the start page is used once; a reload shows the list.
    if (suche.abrechnen)
      void navigate({
        search: (vorher) => ({ ...vorher, abrechnen: undefined }),
        replace: true,
      })
  }

  function fertig({ art, fall, vorher }: FallErgebnis, weiter: boolean) {
    if (!weiter) setBearbeiten(null)
    setZuletzt(art === 'geloescht' ? undefined : fall.id)
    switch (art) {
      case 'angelegt':
        toast({
          text: `„${fall.bezeichnung}“ gespeichert${fall.provision !== null ? `, Provision ${formatEuro(fall.provision)}` : ''}.`,
        })
        return
      case 'geaendert':
        toast({ text: `„${fall.bezeichnung}“ geändert.` })
        return
      case 'geloest':
        toast({
          text: `Gutschrift ${vorher?.gutschrift?.belegnummer ?? ''} gelöst. „${fall.bezeichnung}“ wartet wieder auf die Rechnung.`,
        })
        return
      case 'geloescht':
        toast({
          text: `„${fall.bezeichnung}“ gelöscht.`,
          undo: () =>
            restore.mutate(fall, {
              onSuccess: (zurueck) => setZuletzt(zurueck.id),
              onError: (error) => toast({ text: errorText(error, 'Das hat nicht geklappt.') }),
            }),
        })
        return
    }
  }

  const kopf = (
    <PageHeader
      title="Vermittlungsfälle"
      lead="Aufträge für PV-Anlagen, die Endkunden nach der Beratung beim Anlagenbauer erteilt haben, und die Provision dafür. Die Liste zeigt die Fälle aller Jahre."
      actions={
        <Button variant="primary" onClick={() => setBearbeiten({ art: 'fall', fall: null })} disabled={partner.isPending}>
          Neuer Fall
        </Button>
      }
    />
  )

  if (liste.isPending || partner.isPending) {
    return (
      <>
        {kopf}
        <Loading className="mt-8">Die Vermittlungsfälle werden geladen …</Loading>
      </>
    )
  }

  if (liste.isError || partner.isError) {
    return (
      <>
        {kopf}
        <div className="mt-8 grid justify-items-start gap-3">
          <Notice kind="error">Die Vermittlungsfälle konnten nicht geladen werden. {errorText(liste.error ?? partner.error)}</Notice>
          <Button onClick={() => void Promise.all([liste.refetch(), partner.refetch()])}>Erneut versuchen</Button>
        </div>
      </>
    )
  }

  const faelle = liste.data
  const wartend = faelle.filter(wartetAufRechnung)
  const gezeigt = faelle.filter((fall) => (filter === 'Alle' || fall.status === filter) && passtZurSuche(fall, text))
  const anzahl = (status: VermittlungsfallStatus) => faelle.filter((fall) => fall.status === status).length
  const auftraggeber = sortiert(partner.data)

  return (
    <>
      {kopf}

      {faelle.length === 0 ? (
        <div className="mt-8">
          <EmptyState
            title="Noch kein Vermittlungsfall"
            action={<Button onClick={() => setBearbeiten({ art: 'fall', fall: null })}>Ersten Fall anlegen</Button>}
          >
            Bestellt ein Endkunde nach der Beratung beim Anlagenbauer, hier Projekt, Auftraggeber, Auftrag und Provision festhalten.
          </EmptyState>
        </div>
      ) : (
        <>
          <Kennzahlen
            summen={summen.data}
            fehlgeschlagen={summen.isError}
            imEntwurf={faelle.filter((fall) => fall.status === 'AuftragErteilt' && fall.entwuerfe.length > 0).length}
            wartend={wartend.length}
            onFilter={setFilter}
          />

          {wartend.length > 0 ? (
            <Card className="mt-4 flex flex-wrap items-center justify-between gap-x-6 gap-y-3 px-5 py-4">
              <p className="min-w-0 flex-[1_1_18rem]">
                <strong>{wartend.length === 1 ? '1 Auftrag wartet' : `${wartend.length} Aufträge warten`} auf die Rechnung</strong>
                {wartendSumme && wartendSumme.anzahl === wartend.length ? <> – {formatEuro(wartendSumme.provision)} Provision</> : null}. Ausgewählt und
                abgerechnet ergibt das einen Rechnungsentwurf an den Auftraggeber.
              </p>
              <Button onClick={() => setBearbeiten({ art: 'abrechnen' })} className="max-sm:w-full">
                Abrechnen …
              </Button>
            </Card>
          ) : null}

          <Section title="Alle Fälle" lead="Die neuesten zuerst. Ein Fall öffnet sich zum Ändern; dort steht auch, womit er abgerechnet ist.">
            <Toolbar label="Fälle filtern">
              <Segmented
                label="Stand"
                value={filter}
                onValueChange={setFilter}
                options={[
                  { value: 'Alle', label: 'Alle', count: faelle.length },
                  // Only older cases can still be „Beraten“: the choice is there while one is (or the address asks for it).
                  ...(anzahl('Beraten') > 0 || filter === 'Beraten'
                    ? [
                        {
                          value: 'Beraten' as const,
                          label: statusText.Beraten,
                          count: anzahl('Beraten'),
                        },
                      ]
                    : []),
                  {
                    value: 'AuftragErteilt',
                    label: statusText.AuftragErteilt,
                    count: anzahl('AuftragErteilt'),
                  },
                  {
                    value: 'Abgerechnet',
                    label: statusText.Abgerechnet,
                    count: anzahl('Abgerechnet'),
                  },
                  {
                    value: 'Bezahlt',
                    label: statusText.Bezahlt,
                    count: anzahl('Bezahlt'),
                  },
                ]}
              />
              <div className="sm:w-64">
                <TextField
                  label="Suchen"
                  type="search"
                  autoComplete="off"
                  placeholder="Projekt, Name, Ort, Auftrag"
                  value={text}
                  onChange={(event) => setText(event.target.value)}
                />
              </div>
            </Toolbar>
            <div className="mt-4">
              <FaelleTabelle
                faelle={gezeigt}
                current={zuletzt}
                onOpen={(fall) => setBearbeiten({ art: 'fall', fall })}
                leer={text.trim() !== '' ? 'Kein Fall passt zur Suche.' : 'In diesem Stand ist kein Fall.'}
              />
            </div>
          </Section>
        </>
      )}

      {bearbeiten?.art === 'fall' ? (
        <FallDialog
          key={bearbeiten.fall ? `${bearbeiten.fall.id}-${bearbeiten.fall.version}` : 'neu'}
          mandantId={mandantId}
          fall={bearbeiten.fall}
          partner={auftraggeber}
          onDone={fertig}
          onGutschrift={(fall) => setBearbeiten({ art: 'gutschrift', faelle: [fall] })}
          onClose={() => {
            setBearbeiten(null)
            void liste.refetch()
          }}
        />
      ) : null}

      {bearbeiten?.art === 'abrechnen' ? (
        <AbrechnenDialog
          mandantId={mandantId}
          wartend={wartend}
          onDraft={(entwurf, abgerechnet) => {
            schliessen()
            // The total the server put on the draft, not the sum of the selection: that is what will be issued.
            toast({
              text: `Rechnungsentwurf mit ${faelleAnzahl(abgerechnet.length)}${entwurf.summe !== null ? ` über ${formatEuro(entwurf.summe)}` : ''} angelegt. Jetzt prüfen und ausstellen.`,
            })
            zurRechnung(mandantId, entwurf.id)
          }}
          onGutschrift={(auswahl) => setBearbeiten({ art: 'gutschrift', faelle: auswahl })}
          onClose={schliessen}
        />
      ) : null}

      {bearbeiten?.art === 'gutschrift' ? (
        <GutschriftDialog
          mandantId={mandantId}
          faelle={bearbeiten.faelle}
          onDone={(zugeordnet, belegnummer) => {
            schliessen()
            setZuletzt(zugeordnet[0]?.id)
            toast({
              text: `${zugeordnet.length === 1 ? `„${zugeordnet[0]?.bezeichnung}“ ist` : `${faelleAnzahl(zugeordnet.length)} sind`} mit der Gutschrift ${belegnummer} abgerechnet.`,
            })
          }}
          onClose={schliessen}
        />
      ) : null}
    </>
  )
}

/** Customers first, then the other partners, each by name: an installer is usually a customer. */
function sortiert(partner: readonly StoredRecord[]): StoredRecord[] {
  const name = (eintrag: StoredRecord) => String(eintrag.data['name'] ?? '')
  return [...partner].sort((a, b) => Number(Boolean(b.data['isCustomer'])) - Number(Boolean(a.data['isCustomer'])) || name(a).localeCompare(name(b), 'de-AT'))
}

/**
 * The figures that matter, each opening its cases; counts and sums as the server reports them. „Beraten“ only while the
 * server reports such a case: new cases are always entered with their order.
 */
function Kennzahlen({
  summen,
  fehlgeschlagen,
  imEntwurf,
  wartend,
  onFilter,
}: {
  /** Undefined while the server is asked; the figures then wait calmly. */
  summen: VermittlungsfaelleSummen | undefined
  fehlgeschlagen: boolean
  imEntwurf: number
  wartend: number
  onFilter: (status: VermittlungsfallStatus) => void
}) {
  const offen = '…'
  const wartet = fehlgeschlagen ? 'Die Summen ließen sich gerade nicht laden.' : 'Wird gezählt …'
  const erteilt = summen?.auftragErteilt
  const abgerechnet = summen?.abgerechnet
  const beraten = summen?.beraten && summen.beraten.anzahl > 0 ? summen.beraten : undefined

  return (
    <div className={cx('mt-8 grid gap-3', beraten ? 'lg:grid-cols-3' : 'sm:grid-cols-2')}>
      <Stat
        size="sm"
        label="Auftrag erteilt, noch nicht abgerechnet"
        {...(erteilt ? { amount: erteilt.provision } : { value: offen })}
        tone={wartend > 0 ? 'warning' : 'neutral'}
        sub={
          !erteilt
            ? wartet
            : erteilt.anzahl === 0
              ? 'Kein Auftrag offen.'
              : `${faelleAnzahl(erteilt.anzahl)}${imEntwurf > 0 ? `, davon ${imEntwurf} im Rechnungsentwurf` : ''}. Diese Provision wartet auf die Rechnung.`
        }
        onOpen={() => onFilter('AuftragErteilt')}
        openHint="Diese Fälle anzeigen"
      />
      <Stat
        size="sm"
        label="Abgerechnet, noch nicht bezahlt"
        {...(abgerechnet ? { amount: abgerechnet.provision } : { value: offen })}
        sub={
          !abgerechnet
            ? wartet
            : abgerechnet.anzahl === 0
              ? 'Nichts offen.'
              : `${faelleAnzahl(abgerechnet.anzahl)}, Rechnung oder Gutschrift ist da, das Geld noch nicht.`
        }
        onOpen={() => onFilter('Abgerechnet')}
        openHint="Diese Fälle anzeigen"
      />
      {beraten ? (
        <Stat
          size="sm"
          label="Beraten"
          value={formatNumber(beraten.anzahl)}
          sub={beraten.anzahl === 1 ? 'Älterer Fall noch ohne Auftrag.' : 'Ältere Fälle noch ohne Auftrag.'}
          onOpen={() => onFilter('Beraten')}
          openHint="Diese Fälle anzeigen"
        />
      ) : null}
    </div>
  )
}

function FaelleTabelle({
  faelle,
  current,
  onOpen,
  leer,
}: {
  faelle: VermittlungsfallView[]
  current: string | undefined
  onOpen: (fall: VermittlungsfallView) => void
  leer: string
}) {
  const spalten: Column<VermittlungsfallView>[] = [
    {
      key: 'projekt',
      header: 'Projekt',
      cell: (fall) => (
        <RowTitle
          title={fall.bezeichnung}
          sub={
            <>
              {[fall.endkunde, fall.endkundeOrt].filter(Boolean).join(', ') || 'Ohne Endkunde'}
              {/* On a phone the installer and the state stand here; their columns are left out. */}
              {fall.auftraggeberName ? <span className="sm:hidden"> · {fall.auftraggeberName}</span> : null}
              <span className="mt-1.5 flex flex-wrap items-center gap-x-2 gap-y-1 sm:hidden">
                <Badge tone={statusTon[fall.status]}>{statusText[fall.status]}</Badge>
                <span>{standText(fall)}</span>
              </span>
            </>
          }
        />
      ),
    },
    {
      key: 'auftraggeber',
      header: 'Auftraggeber',
      hideOnPhone: true,
      cell: (fall) =>
        fall.auftraggeberName ? (
          <span className="grid">
            <span>{fall.auftraggeberName}</span>
            {fall.auftragsnummer ? <span className="text-sm text-ink-muted">{fall.auftragsnummer}</span> : null}
          </span>
        ) : (
          <span className="text-ink-muted">–</span>
        ),
    },
    {
      key: 'auftrag',
      header: 'Auftragssumme',
      align: 'right',
      hideOnPhone: true,
      cell: (fall) =>
        fall.auftragssumme !== null ? (
          <span className="grid">
            <Amount value={fall.auftragssumme} />
            {fall.provisionssatzProzent !== null ? <span className="text-sm text-ink-muted">{formatNumber(fall.provisionssatzProzent)} %</span> : null}
          </span>
        ) : (
          <span className="text-ink-muted">–</span>
        ),
    },
    {
      key: 'provision',
      header: 'Provision',
      align: 'right',
      cell: (fall) =>
        fall.provision !== null ? (
          <span className="grid">
            <Amount value={fall.provision} />
            {fall.provisionUeberschrieben ? <span className="text-sm whitespace-nowrap text-warning">von Hand</span> : null}
          </span>
        ) : (
          <span className="text-ink-muted">–</span>
        ),
    },
    {
      key: 'stand',
      header: 'Stand',
      hideOnPhone: true,
      cell: (fall) => (
        <span className="grid justify-items-start gap-1">
          <Badge tone={statusTon[fall.status]}>{statusText[fall.status]}</Badge>
          <span className="text-sm text-ink-muted">{standText(fall)}</span>
        </span>
      ),
    },
  ]

  return <DataTable caption="Vermittlungsfälle" columns={spalten} rows={faelle} rowKey={(fall) => fall.id} onOpen={onOpen} current={current} empty={leer} />
}
