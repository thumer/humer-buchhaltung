import { useQuery, useQueryClient } from '@tanstack/react-query'
import { getRouteApi, Link, useNavigate } from '@tanstack/react-router'
import { useState, type ReactNode } from 'react'
import {
  bankKeys,
  bankUebersichtQuery,
  bankzeilenQuery,
  useRueckbuchung,
  useZuruecknehmen,
  type BankFilter,
  type BankimportErgebnis,
  type BankkontoStand,
  type Bankbewegung,
  type BankNeueBuchung,
  type BankVorschlag,
  type KeinGeschaeftsfallGrund,
} from '../api/bank.ts'
import { errorText } from '../api/queries.ts'
import { useMandantId } from '../app/mandantContext.ts'
import { useSession } from '../auth/session.tsx'
import { Button } from '../ui/Button.tsx'
import { EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { SelectField } from '../ui/Field.tsx'
import { formatCount, formatDate } from '../ui/format.ts'
import { Card, PageHeader, RowButton, RowList, RowTitle, Section, Toolbar } from '../ui/Layout.tsx'
import { Segmented } from '../ui/Segmented.tsx'
import { useToast } from '../ui/Toast.tsx'
import { GelernteRegeln, OffenePosten } from './Abgleich.tsx'
import { AlleEindeutigenDialog, AndereBuchungDialog, KeinGeschaeftsfallDialog, NeueBuchungDialog, ZuordnenDialog, ZuruecknehmenDialog } from './Dialoge.tsx'
import { AuszugImport } from './Import.tsx'
import { formatIban, grundText } from './texte.ts'
import { BankZeile, type ZeileAktionen } from './Zeile.tsx'

// The bank lines of a Mandant, account by account: import a statement, then clear each line – assign it to its Buchung,
// lay a new Buchung into the Eingang, or mark it as no business transaction. Every proposal comes from the server and
// is only a proposal; each step is confirmed by a person and can be taken back while nothing reported hangs on it.

const route = getRouteApi('/m/$mandantId/bank')

type Dialog =
  | { art: 'zuordnen'; zeile: Bankbewegung; vorschlag: BankVorschlag }
  | { art: 'andere'; zeile: Bankbewegung }
  | { art: 'neu'; zeile: Bankbewegung; neueBuchung: BankNeueBuchung }
  | { art: 'kein'; zeile: Bankbewegung; grund: KeinGeschaeftsfallGrund | null }
  | { art: 'alle'; kontoId: string }
  | { art: 'zuruecknehmen'; zeile: Bankbewegung }

const lead = 'Kontoauszüge importieren und jede Zeile klären: einer Buchung zuordnen, eine neue anlegen oder als kein Geschäftsfall markieren.'

export function BankPage() {
  const mandantId = useMandantId()
  return <Bank key={mandantId} mandantId={mandantId} />
}

function Bank({ mandantId }: { mandantId: string }) {
  const suche = route.useSearch()
  const navigate = route.useNavigate()
  const uebersicht = useQuery(bankUebersichtQuery(mandantId))

  const kopf = (actions?: ReactNode) => <PageHeader title="Bank" lead={lead} actions={actions} />

  if (uebersicht.isPending) {
    return (
      <>
        {kopf()}
        <Loading className="mt-8">Die Konten werden geladen …</Loading>
      </>
    )
  }
  if (uebersicht.isError) {
    return (
      <>
        {kopf()}
        <div className="mt-8 grid justify-items-start gap-3">
          <Notice kind="error">Die Konten konnten nicht geladen werden. {errorText(uebersicht.error)}</Notice>
          <Button onClick={() => void uebersicht.refetch()}>Erneut versuchen</Button>
        </div>
      </>
    )
  }

  const konten = uebersicht.data.konten.filter((konto) => konto.isActive)
  const waehlen = (konto: string) => void navigate({ search: (vorher) => ({ ...vorher, konto }), replace: true })

  if (konten.length === 0) {
    return (
      <>
        {kopf()}
        <div className="mt-8">
          <EmptyState title="Noch kein aktives Bankkonto">
            Auszüge werden je Konto importiert. Bitte zuerst in den{' '}
            <Link to="/m/$mandantId/stammdaten/$section" params={{ mandantId, section: 'bank' }}>
              Stammdaten unter „Bankkonten“
            </Link>{' '}
            ein Konto mit seiner IBAN anlegen{uebersicht.data.konten.length > 0 ? ' oder ein bestehendes aktivieren' : ''}.
          </EmptyState>
        </div>
      </>
    )
  }

  const konto = konten.find((eintrag) => eintrag.id === suche.konto) ?? (konten.length === 1 ? konten[0] : undefined)

  if (!konto) {
    return (
      <>
        {kopf()}
        <Section title="Konto wählen" lead={`${formatCount(uebersicht.data.offen, 'Zeile ist', 'Zeilen sind')} über alle Konten noch ungeklärt.`}>
          <RowList>
            {konten.map((eintrag) => (
              <RowButton key={eintrag.id} onClick={() => waehlen(eintrag.id)}>
                <RowTitle title={eintrag.label} sub={<span className="tabular-nums">{formatIban(eintrag.iban)}</span>} />
                <span className="text-ink-muted">{eintrag.offen + eintrag.imEingang === 0 ? 'alles geklärt' : `${eintrag.offen + eintrag.imEingang} ungeklärt`}</span>
              </RowButton>
            ))}
          </RowList>
        </Section>
      </>
    )
  }

  return <Konto key={konto.id} mandantId={mandantId} konto={konto} konten={konten} onKonto={waehlen} />
}

function Konto({
  mandantId,
  konto,
  konten,
  onKonto,
}: {
  mandantId: string
  konto: BankkontoStand
  konten: BankkontoStand[]
  onKonto: (kontoId: string) => void
}) {
  const suche = route.useSearch()
  const navigate = route.useNavigate()
  const zumFormular = useNavigate()
  const queryClient = useQueryClient()
  const toast = useToast()
  const { session } = useSession()
  // The invented example statement is offered only in demo mode, which the server reports with the session.
  const demo = session.status === 'signedIn' && session.demoMode

  const filter: BankFilter = suche.filter ?? 'Offen'
  // Cleared lines come in pages; „Weitere laden“ asks for more.
  const [anzahl, setAnzahl] = useState(100)
  const liste = useQuery({ ...bankzeilenQuery(mandantId, konto.id, filter, anzahl), placeholderData: (vorher) => vorher })
  const zuruecknehmen = useZuruecknehmen(mandantId)
  const rueckbuchung = useRueckbuchung(mandantId)
  const [dialog, setDialog] = useState<Dialog | null>(null)
  const [importOffen, setImportOffen] = useState(false)
  const [laufend, setLaufend] = useState<string | null>(null)

  const nieImportiert = konto.auszuegeAb === null && konto.offen + konto.imEingang + konto.geklaert === 0
  const importZeigen = importOffen || nieImportiert

  const setFilter = (neu: BankFilter) =>
    void navigate({ search: (vorher) => ({ ...vorher, filter: neu === 'Offen' ? undefined : neu }), replace: true })

  function fehlgeschlagen(error: unknown) {
    toast({ text: errorText(error, 'Das hat nicht geklappt. Bitte noch einmal versuchen.') })
    // Someone else may have changed the line meanwhile: the list shows what is there now.
    void queryClient.invalidateQueries({ queryKey: bankKeys.all(mandantId) })
  }

  function rueckgaengig(zeile: Bankbewegung) {
    zuruecknehmen.mutate(
      { id: zeile.id, version: zeile.version },
      { onSuccess: () => toast({ text: 'Zurückgenommen. Die Zeile ist wieder ungeklärt.' }), onError: fehlgeschlagen },
    )
  }

  function zugeordnet(zeilen: Bankbewegung[]) {
    setDialog(null)
    const [einzige] = zeilen
    if (zeilen.length === 1 && einzige) {
      const nummern = einzige.zuordnungen.map((zuordnung) => zuordnung.belegnummer).filter(Boolean)
      toast({ text: `Zugeordnet${nummern.length > 0 ? `: ${nummern.join(', ')}` : ''}.`, undo: () => rueckgaengig(einzige) })
    } else {
      toast({ text: `${formatCount(zeilen.length, 'Zeile', 'Zeilen')} zugeordnet. Jede lässt sich einzeln zurücknehmen.` })
    }
  }

  function importiert(ergebnis: BankimportErgebnis) {
    setImportOffen(false)
    const teile = [
      `${ergebnis.neu} neu`,
      ergebnis.fraglichUebernommen > 0 ? `${ergebnis.fraglichUebernommen} fragliche übernommen` : null,
      ergebnis.schonVorhanden > 0 ? `${ergebnis.schonVorhanden} schon vorhanden` : null,
    ].filter(Boolean)
    toast({ text: `Auszug ${formatDate(ergebnis.von)} bis ${formatDate(ergebnis.bis)} importiert: ${teile.join(', ')}.` })
    if (filter !== 'Offen') setFilter('Offen')
  }

  const aktionen: ZeileAktionen = {
    zuordnen: (zeile, vorschlag) => setDialog({ art: 'zuordnen', zeile, vorschlag }),
    andere: (zeile) => setDialog({ art: 'andere', zeile }),
    neu: (zeile, neueBuchung) => {
      if (neueBuchung) setDialog({ art: 'neu', zeile, neueBuchung })
      else zuBuchungsformular(zeile)
    },
    keinGeschaeftsfall: (zeile, grund) => setDialog({ art: 'kein', zeile, grund }),
    rueckbuchung: (zeile, vorschlag) => {
      const gegenzeileId = vorschlag.rueckbuchungZuId ?? vorschlag.rueckbuchung?.id
      if (!gegenzeileId) return
      setLaufend(zeile.id)
      rueckbuchung.mutate(
        { id: zeile.id, version: zeile.version, gegenzeileId },
        {
          onSuccess: (geklaert) => toast({ text: 'Als Rückbuchung markiert. Beide Zeilen heben sich auf.', undo: () => rueckgaengig(geklaert) }),
          onError: fehlgeschlagen,
          onSettled: () => setLaufend(null),
        },
      )
    },
    zuruecknehmen: (zeile) => {
      // When the server has a sentence about what taking back does, the person reads it first.
      if (zeile.hinweis) {
        setDialog({ art: 'zuruecknehmen', zeile })
        return
      }
      setLaufend(zeile.id)
      zuruecknehmen.mutate(
        { id: zeile.id, version: zeile.version },
        {
          onSuccess: () => toast({ text: 'Zurückgenommen. Die Zeile ist wieder ungeklärt.' }),
          onError: fehlgeschlagen,
          onSettled: () => setLaufend(null),
        },
      )
    },
  }

  function zuBuchungsformular(zeile: Bankbewegung) {
    setDialog(null)
    void zumFormular({ to: '/m/$mandantId/bank/zeile/$bewegungId/buchung', params: { mandantId, bewegungId: zeile.id } })
  }

  const daten = liste.data
  const offenAnzahl = (daten?.offen ?? konto.offen) + (daten?.imEingang ?? konto.imEingang)
  const geklaertAnzahl = daten?.geklaert ?? konto.geklaert
  const ab = daten?.auszuegeAb ?? konto.auszuegeAb
  const bis = daten?.auszuegeBis ?? konto.auszuegeBis

  return (
    <>
      <PageHeader
        title="Bank"
        lead={lead}
        actions={
          importZeigen ? undefined : (
            <Button variant="primary" onClick={() => setImportOffen(true)}>
              Auszug importieren
            </Button>
          )
        }
      />

      <div className="mt-8 grid gap-4">
        {konten.length > 1 ? (
          <div className="sm:max-w-md">
            <SelectField label="Konto" value={konto.id} onChange={(event) => onKonto(event.target.value)}>
              {konten.map((eintrag) => (
                <option key={eintrag.id} value={eintrag.id}>
                  {eintrag.label} · {formatIban(eintrag.iban)}
                </option>
              ))}
            </SelectField>
          </div>
        ) : (
          <p>
            <span className="font-semibold">{konto.label}</span> <span className="text-ink-muted tabular-nums">{formatIban(konto.iban)}</span>
          </p>
        )}

        {nieImportiert ? null : (
          <p className="text-ink-muted">
            <span className="font-semibold text-ink">{daten?.offen ?? konto.offen} ungeklärt</span> · {geklaertAnzahl} geklärt · im Eingang {daten?.imEingang ?? konto.imEingang}
            {ab && bis ? ` · Auszüge vom ${formatDate(ab)} bis ${formatDate(bis)}` : ''}
          </p>
        )}
      </div>

      {importZeigen ? (
        <Section
          title="Auszug importieren"
          lead={nieImportiert ? 'Für dieses Konto ist noch kein Auszug da. Am besten den Zeitraum seit Jahresbeginn als CSV aus Mein ELBA exportieren.' : undefined}
        >
          <AuszugImport
            mandantId={mandantId}
            konto={konto}
            demo={demo}
            onImportiert={importiert}
            onAbbrechen={nieImportiert ? undefined : () => setImportOffen(false)}
          />
        </Section>
      ) : null}

      {nieImportiert ? null : (
        <Section title="Bankzeilen" lead="Die neuesten zuerst. Jeder Vorschlag ist nur ein Vorschlag: Zugeordnet oder gebucht wird erst, wenn er bestätigt ist.">
          <Toolbar
            label="Bankzeilen filtern"
            end={
              daten && daten.eindeutig > 0 ? (
                <Button onClick={() => setDialog({ art: 'alle', kontoId: konto.id })}>Alle eindeutigen zuordnen ({daten.eindeutig})</Button>
              ) : undefined
            }
          >
            <Segmented<BankFilter>
              label="Stand"
              value={filter}
              onValueChange={setFilter}
              options={[
                { value: 'Offen', label: 'Ungeklärt', count: offenAnzahl },
                { value: 'Geklaert', label: 'Geklärt', count: geklaertAnzahl },
                { value: 'Alle', label: 'Alle', count: offenAnzahl + geklaertAnzahl },
              ]}
            />
          </Toolbar>

          <div className="mt-4">
            {liste.isPending ? (
              <Loading>Die Bankzeilen werden geladen …</Loading>
            ) : liste.isError ? (
              <div className="grid justify-items-start gap-3">
                <Notice kind="error">Die Bankzeilen konnten nicht geladen werden. {errorText(liste.error)}</Notice>
                <Button onClick={() => void liste.refetch()}>Erneut versuchen</Button>
              </div>
            ) : liste.data.zeilen.length === 0 ? (
              <EmptyState title={filter === 'Offen' ? 'Alles geklärt' : 'Keine Zeilen'}>
                {filter === 'Offen' ? 'Jede Zeile dieses Kontos ist zugeordnet, im Eingang oder als kein Geschäftsfall markiert.' : 'In diesem Stand ist keine Zeile.'}
              </EmptyState>
            ) : (
              <Card>
                <ul className="divide-y divide-line">
                  {liste.data.zeilen.map((zeile) => (
                    <BankZeile key={zeile.id} mandantId={mandantId} zeile={zeile} aktionen={aktionen} beschaeftigt={laufend === zeile.id} />
                  ))}
                </ul>
                {liste.data.weitere > 0 ? (
                  <div className="border-t border-line px-4 py-3">
                    <Button size="sm" disabled={liste.isFetching} onClick={() => setAnzahl((bisher) => bisher + 100)}>
                      {liste.isFetching ? 'Wird geladen …' : `Weitere ${formatCount(Math.min(liste.data.weitere, 100), 'Zeile', 'Zeilen')} laden`}
                    </Button>
                  </div>
                ) : null}
              </Card>
            )}
          </div>
        </Section>
      )}

      <Section title="Abgleich">
        <div className="grid gap-2">
          <OffenePosten mandantId={mandantId} kontoId={konto.id} />
          <GelernteRegeln mandantId={mandantId} />
        </div>
      </Section>

      {dialog?.art === 'zuordnen' ? (
        <ZuordnenDialog mandantId={mandantId} zeile={dialog.zeile} vorschlag={dialog.vorschlag} onDone={zugeordnet} onClose={() => setDialog(null)} />
      ) : null}
      {dialog?.art === 'andere' ? <AndereBuchungDialog mandantId={mandantId} zeile={dialog.zeile} onDone={zugeordnet} onClose={() => setDialog(null)} /> : null}
      {dialog?.art === 'neu' ? (
        <NeueBuchungDialog
          mandantId={mandantId}
          zeile={dialog.zeile}
          neueBuchung={dialog.neueBuchung}
          onDone={(zeile) => {
            setDialog(null)
            toast({ text: 'In den Eingang gelegt. Dort bestätigt, ist die Zeile zugeordnet.', undo: () => rueckgaengig(zeile) })
          }}
          onFormular={() => zuBuchungsformular(dialog.zeile)}
          onClose={() => setDialog(null)}
        />
      ) : null}
      {dialog?.art === 'kein' ? (
        <KeinGeschaeftsfallDialog
          mandantId={mandantId}
          zeile={dialog.zeile}
          grund={dialog.grund}
          onDone={(zeile) => {
            setDialog(null)
            toast({ text: `Als kein Geschäftsfall markiert${zeile.grund ? ` (${grundText[zeile.grund]})` : ''}.`, undo: () => rueckgaengig(zeile) })
          }}
          onClose={() => setDialog(null)}
        />
      ) : null}
      {dialog?.art === 'alle' ? <AlleEindeutigenDialog mandantId={mandantId} kontoId={dialog.kontoId} onDone={zugeordnet} onClose={() => setDialog(null)} /> : null}
      {dialog?.art === 'zuruecknehmen' ? (
        <ZuruecknehmenDialog
          mandantId={mandantId}
          zeile={dialog.zeile}
          onDone={() => {
            setDialog(null)
            toast({ text: 'Zurückgenommen. Die Zeile ist wieder ungeklärt.' })
          }}
          onClose={() => setDialog(null)}
        />
      ) : null}
    </>
  )
}
