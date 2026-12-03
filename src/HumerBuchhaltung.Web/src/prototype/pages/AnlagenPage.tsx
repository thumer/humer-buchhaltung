import { useQuery } from '@tanstack/react-query'
import { useState, type ReactNode } from 'react'
import {
  anlagenverzeichnisQuery,
  useDeleteWirtschaftsgut,
  useRecordAbgang,
  useRestoreWirtschaftsgut,
  useRevokeAbgang,
  useUpdateWirtschaftsgut,
  type Anlagenverzeichnis,
  type AnlagenverzeichnisEintrag,
  type AnlagenverzeichnisSummen,
  type WirtschaftsgutDetail,
  type WirtschaftsgutStand,
} from '../../api/anlagenverzeichnis.ts'
import { ApiError } from '../../api/client.ts'
import { errorText } from '../../api/queries.ts'
import { useBereiche } from '../../app/bereiche.ts'
import { useJahr, useMandantId } from '../../app/mandantContext.ts'
import { Button } from '../../ui/Button.tsx'
import { cx } from '../../ui/cx.ts'
import { Badge, EmptyState, Loading, Notice } from '../../ui/Feedback.tsx'
import { Stat } from '../../ui/Figures.tsx'
import { formatCount, formatDate, formatEuro } from '../../ui/format.ts'
import { Amount, PageHeader, Section } from '../../ui/Layout.tsx'
import { DataTable, type Column } from '../../ui/Table.tsx'
import { useToast } from '../../ui/Toast.tsx'
import { prototypRoutes } from '../routes.ts'
import { AbgangDialog } from './anlagen/AbgangDialog.tsx'
import { SummeDialog, type SummePosten } from './anlagen/SummeDialog.tsx'
import { endeInWorten } from './anlagen/texte.ts'
import { WirtschaftsgutDialog } from './anlagen/WirtschaftsgutDialog.tsx'
import { WirtschaftsgutForm, type Herkunft } from './anlagen/WirtschaftsgutForm.tsx'

// The asset register as the printed sheet per year ("Anlagenverzeichnis"), with the few figures
// that matter above it. Every figure comes from the server, which calculates it with the rules of
// the chosen year. One Wirtschaftsgut opens in a wide dialog with its plan over all years: the
// register needs the full width for its columns, as on paper, and the plan is a look into one line
// that is opened and closed again. The address keeps it (?wirtschaftsgut=), Escape and Back close
// it, and on a phone the dialog takes the screen. Opened from the list behind a sum, it stands on
// top of that list, and closing it leads back there.
//
// The actions: "Wirtschaftsgut erfassen" (the one main action: bought in these books) and "Bestand
// übernehmen" (from earlier books, with the book value of 31.12.2025) above the register; change and
// Abgang from the opened plan, each in a dialog of its own on top. Deleting, changing and an Abgang
// can be undone from the message that follows, so none of them asks beforehand.

type Summe = 'afa' | 'buchwert'

type Bearbeiten = { art: 'neu'; herkunft: Herkunft } | { art: 'aendern'; detail: WirtschaftsgutDetail }

export function AnlagenPage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const { wirtschaftsgut: offenId } = prototypRoutes.anlagen.useSearch()
  const navigate = prototypRoutes.anlagen.useNavigate()
  const toast = useToast()
  const [summe, setSumme] = useState<Summe | null>(null)
  const [bearbeiten, setBearbeiten] = useState<Bearbeiten | null>(null)
  const [abgangFuer, setAbgangFuer] = useState<WirtschaftsgutDetail | null>(null)

  const verzeichnis = useQuery(anlagenverzeichnisQuery(mandantId, jahr))
  const update = useUpdateWirtschaftsgut(mandantId)
  const remove = useDeleteWirtschaftsgut(mandantId)
  const restore = useRestoreWirtschaftsgut(mandantId)
  const record = useRecordAbgang(mandantId)
  const revoke = useRevokeAbgang(mandantId)
  const busy = update.isPending || remove.isPending || restore.isPending || record.isPending || revoke.isPending
  const bereiche = useBereiche(mandantId, jahr)
  // A Privatperson without a business keeps its work equipment for the Arbeitnehmerveranlagung here.
  const nurArbeitsmittel = bereiche.veranlagung && !bereiche.betrieb

  function oeffnen(id: string) {
    void navigate({ search: (previous) => ({ ...previous, wirtschaftsgut: id }) })
  }

  function schliessen() {
    void navigate({ search: (previous) => ({ ...previous, wirtschaftsgut: undefined }), replace: true })
  }

  /** A failed undo or action says why in the same place the success would have. */
  function fehlgeschlagen(error: unknown) {
    toast({ text: errorText(error, 'Das hat nicht geklappt.') })
  }

  function gespeichert(saved: WirtschaftsgutStand, before: WirtschaftsgutStand | null) {
    setBearbeiten(null)
    const name = saved.data.bezeichnung ?? 'Wirtschaftsgut'
    if (!before) {
      toast({ text: `„${name}“ ${saved.data.uebernahme ? 'übernommen' : 'erfasst'}.` })
      oeffnen(saved.id)
      return
    }
    toast({
      text: `Änderungen an „${name}“ gespeichert.`,
      undo: () => update.mutate({ id: saved.id, version: saved.version, data: before.data }, { onError: fehlgeschlagen }),
    })
  }

  function loeschen(detail: WirtschaftsgutDetail) {
    remove.mutate(
      { id: detail.stand.id, version: detail.stand.version },
      {
        onSuccess: (deleted) => {
          setBearbeiten(null)
          schliessen()
          toast({
            text: `„${deleted.data.bezeichnung ?? 'Wirtschaftsgut'}“ gelöscht.`,
            undo: () => restore.mutate(deleted, { onSuccess: (back) => oeffnen(back.id), onError: fehlgeschlagen }),
          })
        },
        onError: fehlgeschlagen,
      },
    )
  }

  function abgangErfasst(saved: WirtschaftsgutStand) {
    setAbgangFuer(null)
    toast({
      text: `Abgang von „${saved.data.bezeichnung ?? 'Wirtschaftsgut'}“ erfasst.`,
      undo: () => revoke.mutate({ id: saved.id, version: saved.version }, { onError: fehlgeschlagen }),
    })
  }

  function abgangZuruecknehmen(detail: WirtschaftsgutDetail) {
    const abgang = detail.stand.abgang
    revoke.mutate(
      { id: detail.stand.id, version: detail.stand.version },
      {
        onSuccess: (saved) =>
          toast({
            text: `Abgang von „${saved.data.bezeichnung ?? 'Wirtschaftsgut'}“ zurückgenommen.`,
            undo: abgang ? () => record.mutate({ id: saved.id, version: saved.version, data: abgang }, { onError: fehlgeschlagen }) : undefined,
          }),
        onError: fehlgeschlagen,
      },
    )
  }

  const kopf = (
    <PageHeader
      title={nurArbeitsmittel ? 'Arbeitsmittel' : 'Anlagen und Abschreibung'}
      lead={
        nurArbeitsmittel
          ? 'Ein teures Arbeitsmittel wie ein Notebook zählt nicht im Jahr des Kaufs auf einmal, sondern verteilt über die Jahre, in denen es genutzt wird. Mit welcher Zeile es in der Arbeitnehmerveranlagung zählt, steht beim Arbeitsmittel.'
          : 'Was eine Anlage kostet, zählt nicht im Jahr des Kaufs auf einmal als Ausgabe, sondern verteilt über die Jahre, in denen sie genutzt wird. Der Anteil eines Jahres ist die Abschreibung.'
      }
      actions={
        <>
          <Button onClick={() => setBearbeiten({ art: 'neu', herkunft: 'uebernommen' })}>Bestand übernehmen</Button>
          <Button variant="primary" onClick={() => setBearbeiten({ art: 'neu', herkunft: 'angeschafft' })}>
            {nurArbeitsmittel ? 'Arbeitsmittel erfassen' : 'Wirtschaftsgut erfassen'}
          </Button>
        </>
      }
    />
  )

  // The dialogs stay in the same place whatever the register shows, so that they are not mounted anew.
  const dialoge = (
    <>
      {offenId ? (
        <WirtschaftsgutDialog
          key={`${offenId}-${jahr}`}
          mandantId={mandantId}
          id={offenId}
          bezeichnung={verzeichnis.data?.zeilen.find((zeile) => zeile.id === offenId)?.bezeichnung}
          jahr={jahr}
          busy={busy}
          onAendern={(detail) => setBearbeiten({ art: 'aendern', detail })}
          onAbgang={setAbgangFuer}
          onAbgangZuruecknehmen={abgangZuruecknehmen}
          onClose={schliessen}
        />
      ) : null}

      {bearbeiten ? (
        <WirtschaftsgutForm
          key={bearbeiten.art === 'aendern' ? `${bearbeiten.detail.stand.id}-${bearbeiten.detail.stand.version}` : bearbeiten.herkunft}
          mandantId={mandantId}
          stand={bearbeiten.art === 'aendern' ? bearbeiten.detail.stand : null}
          herkunft={bearbeiten.art === 'neu' ? bearbeiten.herkunft : undefined}
          onSaved={gespeichert}
          onDelete={bearbeiten.art === 'aendern' ? () => loeschen(bearbeiten.detail) : undefined}
          onClose={() => setBearbeiten(null)}
        />
      ) : null}

      {abgangFuer ? <AbgangDialog mandantId={mandantId} stand={abgangFuer.stand} onSaved={abgangErfasst} onClose={() => setAbgangFuer(null)} /> : null}
    </>
  )

  if (verzeichnis.isPending) {
    return (
      <>
        {kopf}
        <Loading className="mt-8">Das Anlagenverzeichnis wird geladen …</Loading>
        {dialoge}
      </>
    )
  }

  if (verzeichnis.isError) {
    // A year without a rule set is not a fault of the page: the server says which year and why.
    const ohneRegelwerk = verzeichnis.error instanceof ApiError && verzeichnis.error.status === 422
    return (
      <>
        {kopf}
        <Notice kind={ohneRegelwerk ? 'warning' : 'error'} className="mt-8">
          {ohneRegelwerk ? verzeichnis.error.message : `Das Anlagenverzeichnis konnte nicht geladen werden. ${errorText(verzeichnis.error)}`}
        </Notice>
        {dialoge}
      </>
    )
  }

  return (
    <>
      {kopf}
      <Register
        verzeichnis={verzeichnis.data}
        jahr={jahr}
        nurArbeitsmittel={nurArbeitsmittel}
        offenId={offenId}
        onOpen={oeffnen}
        onSumme={setSumme}
        onUebernehmen={() => setBearbeiten({ art: 'neu', herkunft: 'uebernommen' })}
      />

      {summe ? (
        <SummeDialog
          {...summeTexte(summe, jahr, nurArbeitsmittel)}
          posten={postenFuer(summe, verzeichnis.data.zeilen)}
          summe={summe === 'afa' ? verzeichnis.data.summen.abschreibung : verzeichnis.data.summen.buchwertEnde}
          jahr={jahr}
          onOpen={(eintrag) => oeffnen(eintrag.id)}
          onClose={() => setSumme(null)}
        />
      ) : null}

      {dialoge}
    </>
  )
}

function Register({
  verzeichnis,
  jahr,
  nurArbeitsmittel,
  offenId,
  onOpen,
  onSumme,
  onUebernehmen,
}: {
  verzeichnis: Anlagenverzeichnis
  jahr: number
  nurArbeitsmittel: boolean
  offenId: string | undefined
  onOpen: (id: string) => void
  onSumme: (summe: Summe) => void
  onUebernehmen: () => void
}) {
  const { zeilen, summen, endetBald } = verzeichnis
  const offenFehlt = offenId !== undefined && !zeilen.some((zeile) => zeile.id === offenId)

  // With exactly one, the figure opens its plan; several are only named in the line below it.
  const einzigesBald = endetBald.length === 1 ? endetBald[0] : undefined
  const nachgerechnet = zeilen.some((zeile) => zeile.zeile.rekonstruiert)

  return (
    <>
      {verzeichnis.abgeschlossen ? (
        <Notice className="mt-6">
          Das Jahr {jahr} ist abgeschlossen. Was das Anlagenverzeichnis {jahr} ändern würde, lässt sich nicht mehr speichern; eine Korrektur ist ein eigener Vorgang im offenen Jahr.
        </Notice>
      ) : null}

      {offenFehlt ? (
        <Notice kind="info" className="mt-6">
          Das gewählte Wirtschaftsgut steht nicht im Anlagenverzeichnis {jahr}; sein Plan ist trotzdem geöffnet.
        </Notice>
      ) : null}

      <div className="mt-8 grid gap-3 sm:grid-cols-3">
        <Stat label={`Abschreibung ${jahr}`} amount={summen.abschreibung} sub={nurArbeitsmittel ? 'Was davon in der Arbeitnehmerveranlagung zählt, zeigt die Seite „Veranlagung“.' : `Geht als Ausgabe in die Gewinnermittlung ${jahr}.`} onOpen={() => onSumme('afa')} />
        <Stat label={`Buchwert Ende ${jahr}`} amount={summen.buchwertEnde} sub="Was die Anlagen am 31.12. laut Plan noch wert sind." onOpen={() => onSumme('buchwert')} />
        <Stat
          label="Endet bald"
          value={endetBald.length === 0 ? 'Nichts' : formatCount(endetBald.length, 'Wirtschaftsgut', 'Wirtschaftsgüter')}
          sub={
            endetBald.length === 0
              ? `Keine Abschreibung endet ${jahr} oder ${jahr + 1}.`
              : endetBald.map((eintrag) => `${eintrag.bezeichnung}: letzte Abschreibung ${eintrag.letztesJahr}`).join(' · ')
          }
          onOpen={einzigesBald ? () => onOpen(einzigesBald.id) : undefined}
          openHint="Plan anzeigen"
        />
      </div>

      <Section
        title={`Anlagenverzeichnis ${jahr}`}
        lead={
          nachgerechnet
            ? nurArbeitsmittel
              ? `Eine Zeile je Wirtschaftsgut – so wie auf dem Blatt. ${jahr} liegt vor der Übernahme: Die Zeilen übernommener Arbeitsmittel sind aus dem Plan nachgerechnet.`
              : `Eine Zeile je Wirtschaftsgut – so wie auf dem Blatt. ${jahr} liegt vor dem Beginn dieser Bücher: Die Zeilen übernommener Wirtschaftsgüter sind aus dem Plan nachgerechnet.`
            : 'Eine Zeile je Wirtschaftsgut – so wie auf dem Blatt. Eine Zeile öffnen zeigt den Plan über alle Jahre.'
        }
      >
        {zeilen.length === 0 ? (
          <EmptyState title={`${jahr} war noch kein Wirtschaftsgut in Betrieb.`} action={<Button onClick={onUebernehmen}>Bestand übernehmen</Button>}>
            {nurArbeitsmittel
              ? 'Was schon früher gekauft und in einer Veranlagung abgeschrieben wurde, kommt mit seinem Buchwert zum Ende des Vorjahres herein.'
              : 'Was vor 2026 angeschafft wurde, kommt mit seinem Buchwert vom 31.12.2025 herein.'}
          </EmptyState>
        ) : (
          <DataTable
            caption={`Anlagenverzeichnis ${jahr}`}
            // Dense like the printed sheet, so that the name keeps its width beside six figures.
            dense
            columns={spalten(jahr, summen)}
            rows={zeilen}
            rowKey={(zeile) => zeile.id}
            onOpen={(zeile) => onOpen(zeile.id)}
            current={offenId}
            // Fully depreciated lines stay on the sheet, but quiet.
            rowTone={(zeile) => (zeile.zeile.verlauf === 'Abgeschrieben' ? 'quiet' : undefined)}
          />
        )}
        <Begriffe nurArbeitsmittel={nurArbeitsmittel} />
      </Section>
    </>
  )
}

function spalten(jahr: number, summen: AnlagenverzeichnisSummen): Column<AnlagenverzeichnisEintrag>[] {
  const mitAbgang = summen.abgang !== 0
  const liste: (Column<AnlagenverzeichnisEintrag> | null)[] = [
    {
      key: 'bezeichnung',
      header: (
        <span className="grid">
          <span>Bezeichnung</span>
          <span className="max-sm:hidden">Lieferant</span>
        </span>
      ),
      cell: (eintrag) => <Bezeichnung eintrag={eintrag} jahr={jahr} />,
      footer: (
        <>
          Summe<span className="max-sm:hidden">, {formatCount(summen.anzahl, 'Wirtschaftsgut', 'Wirtschaftsgüter')}</span>
        </>
      ),
    },
    {
      // Two columns of the sheet in one, as two lines: the register needs the width for amounts.
      key: 'inbetriebnahme',
      header: <ZweiZeilen first="In Betrieb seit" second="Nutzungsdauer" />,
      hideOnPhone: true,
      cell: (eintrag) => (
        <span className="grid gap-0.5">
          <span className="tabular-nums">{formatDate(eintrag.inbetriebnahme)}</span>
          <span className="text-sm text-ink-muted">{formatCount(eintrag.nutzungsdauerJahre, 'Jahr', 'Jahre')}</span>
        </span>
      ),
    },
    {
      key: 'anschaffungskosten',
      header: <ZweiZeilen first="Anschaffungs-" second="kosten" label="Anschaffungskosten" />,
      align: 'right',
      hideOnPhone: true,
      cell: (eintrag) => <Amount value={eintrag.zeile.anschaffungskosten} />,
      footer: <Amount value={summen.anschaffungskosten} />,
    },
    {
      key: 'buchwertBeginn',
      header: <ZweiZeilen first="Buchwert" second="1.1." />,
      align: 'right',
      hideOnPhone: true,
      cell: (eintrag) => <Amount value={eintrag.zeile.buchwertBeginn} />,
      footer: <Amount value={summen.buchwertBeginn} />,
    },
    {
      key: 'zugang',
      header: <ZweiZeilen first="Zugang" second={String(jahr)} />,
      align: 'right',
      hideOnPhone: true,
      cell: (eintrag) => (eintrag.zeile.zugang === 0 ? <Strich wort="kein Zugang" /> : <Amount value={eintrag.zeile.zugang} />),
      footer: <Amount value={summen.zugang} />,
    },
    {
      key: 'afa',
      header: <ZweiZeilen first="Abschreibung" second={String(jahr)} />,
      align: 'right',
      cell: (eintrag) => <Amount value={eintrag.zeile.abschreibung} />,
      footer: <Amount value={summen.abschreibung} />,
    },
    // On the sheet only in a year in which something left.
    mitAbgang
      ? {
          key: 'abgang',
          header: <ZweiZeilen first="Abgang" second={String(jahr)} />,
          align: 'right',
          hideOnPhone: true,
          cell: (eintrag) => (eintrag.zeile.verlauf === 'ScheidetAus' ? <Amount value={eintrag.zeile.abgang} /> : <Strich wort="kein Abgang" />),
          footer: <Amount value={summen.abgang} />,
        }
      : null,
    {
      key: 'buchwertEnde',
      header: <ZweiZeilen first="Buchwert" second="31.12." />,
      align: 'right',
      cell: (eintrag) => <Amount value={eintrag.zeile.buchwertEnde} />,
      footer: <Amount value={summen.buchwertEnde} />,
    },
  ]
  return liste.filter((spalte): spalte is Column<AnlagenverzeichnisEintrag> => spalte !== null)
}

function Strich({ wort }: { wort: string }) {
  return (
    <span className="text-ink-muted">
      <span aria-hidden="true">–</span>
      <span className="sr-only">{wort}</span>
    </span>
  )
}

/** A column header in two lines, for the long names of the printed sheet. */
function ZweiZeilen({ first, second, label }: { first: string; second: string; label?: string }) {
  const zeilen = (
    <span className="grid" aria-hidden={label ? true : undefined}>
      <span>{first}</span>
      <span>{second}</span>
    </span>
  )
  if (!label) return zeilen
  // A word broken over two lines is read as one word.
  return (
    <>
      {zeilen}
      <span className="sr-only">{label}</span>
    </>
  )
}

function Bezeichnung({ eintrag, jahr }: { eintrag: AnlagenverzeichnisEintrag; jahr: number }) {
  const { verlauf } = eintrag.zeile
  const abgeschrieben = verlauf === 'Abgeschrieben'
  return (
    <span className="grid justify-items-start gap-1">
      {/* Long German words may break, so that two amounts fit beside the name on a phone. */}
      <span className={cx('hyphens-auto [overflow-wrap:anywhere]', !abgeschrieben && 'font-semibold')}>{eintrag.bezeichnung}</span>
      <span className="text-sm text-ink-muted max-sm:hidden">{eintrag.lieferant ?? 'Lieferant unbekannt'}</span>
      {/* On a phone only the essentials: the supplier stays in the opened Wirtschaftsgut. */}
      <span className="text-sm text-ink-muted sm:hidden">
        {abgeschrieben || verlauf === 'ScheidetAus'
          ? endeInWorten(eintrag, jahr)
          : `seit ${formatDate(eintrag.inbetriebnahme)}, ${formatCount(eintrag.nutzungsdauerJahre, 'Jahr', 'Jahre')}`}
      </span>
      <span className="flex flex-wrap gap-1.5 empty:hidden">
        {/* The row shows the plan; the Veranlagung takes these at once, so the row says it. */}
        {eintrag.veranlagungBehandlung === 'Sofortabzug' ? <Badge>Veranlagung: sofort abgesetzt</Badge> : null}
        {eintrag.veranlagungBehandlung === 'Mobiliar' ? <Badge>Veranlagung: Mobiliar</Badge> : null}
        {verlauf === 'EndetImJahr' ? <Badge tone="accent">Endet {jahr}</Badge> : null}
        {verlauf === 'ScheidetAus' ? <Badge>Abgang {eintrag.abgangDatum ? formatDate(eintrag.abgangDatum) : jahr}</Badge> : null}
        {eintrag.abweichung ? (
          // Short on a phone, so that two amounts still fit beside the name.
          <Badge tone="warning">
            <span className="max-sm:hidden">Buchwert weicht ab</span>
            <span className="sm:hidden">Abweichung</span>
          </Badge>
        ) : null}
        {abgeschrieben ? (
          // On a phone the line above says it; the badge would not leave room for the amounts.
          <span className="max-sm:hidden">
            <Badge>Abgeschrieben</Badge>
          </span>
        ) : null}
      </span>
    </span>
  )
}

function summeTexte(summe: Summe, jahr: number, nurArbeitsmittel: boolean): { title: string; description: string } {
  return summe === 'afa'
    ? {
        title: `Abschreibung ${jahr}`,
        description: nurArbeitsmittel
          ? `Was jedes Arbeitsmittel ${jahr} zur Abschreibung beiträgt. Was davon in der Arbeitnehmerveranlagung zählt, zeigt die Seite „Veranlagung“.`
          : `Was jedes Wirtschaftsgut ${jahr} zur Abschreibung beiträgt. Die Summe geht als Ausgabe in die Gewinnermittlung.`,
      }
    : { title: `Buchwert Ende ${jahr}`, description: `Was jedes Wirtschaftsgut am 31.12.${jahr} laut Plan noch wert ist. Fertig abgeschriebene stehen mit ${formatEuro(0)} nicht in der Liste.` }
}

function postenFuer(summe: Summe, zeilen: readonly AnlagenverzeichnisEintrag[]): SummePosten[] {
  return zeilen
    .map((eintrag) => ({ eintrag, betrag: summe === 'afa' ? eintrag.zeile.abschreibung : eintrag.zeile.buchwertEnde }))
    .filter((entry) => entry.betrag !== 0)
}

/** The few words of the sheet that need one sentence each, right below it. */
function Begriffe({ nurArbeitsmittel }: { nurArbeitsmittel: boolean }) {
  return (
    <dl className="mt-6 grid max-w-4xl gap-x-8 gap-y-4 text-sm sm:grid-cols-2">
      <Begriff term="Wirtschaftsgut">
        {nurArbeitsmittel
          ? 'Ein Arbeitsmittel, das für sich abgeschrieben wird, etwa ein Notebook oder ein Bildschirm.'
          : 'Ein Teil einer Anlage, das für sich abgeschrieben wird, etwa die Module oder der Wechselrichter.'}
      </Begriff>
      <Begriff term="Buchwert">Anschaffungskosten weniger allem, was bisher abgeschrieben wurde: was das Wirtschaftsgut laut Plan noch wert ist.</Begriff>
      <Begriff term="Nutzungsdauer">So viele Jahre wird das Wirtschaftsgut voraussichtlich genutzt – und so lange abgeschrieben.</Begriff>
      <Begriff term="Zugang">Im Jahr der Inbetriebnahme kommen die Anschaffungskosten neu ins Verzeichnis.</Begriff>
      <Begriff term="Halbjahresregel">
        Geht etwas erst in der zweiten Jahreshälfte in Betrieb, zählt im ersten Jahr nur die halbe Jahresabschreibung; der Plan läuft dafür ein Jahr länger.
      </Begriff>
      <Begriff term="Übernahme">
        {nurArbeitsmittel
          ? 'Was schon früher gekauft und in einer Veranlagung abgeschrieben wurde, kommt mit seinem Buchwert zu einem 31.12. herein, ohne die alten Belege; ab dem Jahr danach geht der Plan weiter.'
          : 'Was vor 2026 angeschafft wurde, kommt mit seinem Buchwert vom 31.12.2025 aus dem bisherigen Anlagenverzeichnis herein, ohne die alten Belege.'}
      </Begriff>
      <Begriff term="Abgang">
        {nurArbeitsmittel
          ? 'Verkauft, kaputt oder nur noch privat genutzt: Danach wird nichts mehr abgeschrieben. Bis 30.06. zählt in diesem Jahr die halbe Abschreibung, danach die ganze.'
          : 'Verkauft, verschrottet oder privat entnommen: Der Restbuchwert geht mit. Bis 30.06. zählt in diesem Jahr die halbe Abschreibung, danach die ganze.'}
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
