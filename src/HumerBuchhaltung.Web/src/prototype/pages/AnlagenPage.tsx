import { useQuery } from '@tanstack/react-query'
import { useRef, useState, type ReactNode } from 'react'
import { useJahr, useMandantId } from '../../app/mandantContext.ts'
import { cx } from '../../ui/cx.ts'
import { Badge, Loading, Notice } from '../../ui/Feedback.tsx'
import { Stat } from '../../ui/Figures.tsx'
import { formatDate, formatEuro } from '../../ui/format.ts'
import { Amount, PageHeader, Section } from '../../ui/Layout.tsx'
import { DataTable, type Column } from '../../ui/Table.tsx'
import { PrototypeNotice } from '../components/PrototypeNotice.tsx'
import type { Partner } from '../model.ts'
import { prototypStammdatenQuery, wirtschaftsgueterQuery } from '../queries.ts'
import { prototypRoutes } from '../routes.ts'
import { endetBald, registerFuer, summenVon, type RegisterSummen, type RegisterZeile } from './anlagen/register.ts'
import { SummeDialog, type SummePosten } from './anlagen/SummeDialog.tsx'
import { WirtschaftsgutDialog } from './anlagen/WirtschaftsgutDialog.tsx'

// The asset register as the printed sheet per year ("Anlagenverzeichnis"), with the few figures
// that matter above it. One Wirtschaftsgut opens in a wide dialog with its plan over all years:
// the register needs the full width for its columns, as on paper, and the plan is a look into one
// line that is opened and closed again. The address keeps it (?wirtschaftsgut=), Escape and Back
// close it, and on a phone the dialog takes the screen.

type Summe = 'afa' | 'buchwert'

export function AnlagenPage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const { wirtschaftsgut: offenId } = prototypRoutes.anlagen.useSearch()
  const navigate = prototypRoutes.anlagen.useNavigate()
  const [summe, setSumme] = useState<Summe | null>(null)

  const wirtschaftsgueter = useQuery(wirtschaftsgueterQuery(mandantId))
  const stammdaten = useQuery(prototypStammdatenQuery(mandantId))

  // The shared Dialog has no trigger here, so Radix does not put the focus back on closing.
  // It goes back to where the Wirtschaftsgut was opened from, or else to its row.
  const opener = useRef<HTMLElement | null>(null)
  const register = useRef<HTMLDivElement>(null)

  function oeffnen(id: string) {
    // Opened from the list behind a sum, that list closes: the figure that opened it takes the focus back.
    if (summe === null) opener.current = document.activeElement instanceof HTMLElement ? document.activeElement : null
    setSumme(null)
    void navigate({ search: (previous) => ({ ...previous, wirtschaftsgut: id }) })
  }

  function summeOeffnen(welche: Summe) {
    opener.current = document.activeElement instanceof HTMLElement ? document.activeElement : null
    setSumme(welche)
  }

  function summeSchliessen() {
    setSumme(null)
    const ziel = opener.current
    opener.current = null
    setTimeout(() => ziel?.focus(), 0)
  }

  function schliessen() {
    const id = offenId
    void navigate({ search: (previous) => ({ ...previous, wirtschaftsgut: undefined }), replace: true }).then(() =>
      setTimeout(() => {
        const zeile = id ? register.current?.querySelector(`[data-wirtschaftsgut="${CSS.escape(id)}"]`)?.closest('tr') : null
        const ziel = opener.current?.isConnected ? opener.current : zeile
        ziel?.focus()
        opener.current = null
      }, 0),
    )
  }

  const kopf = (
    <>
      <PrototypeNotice />
      <PageHeader
        title="Anlagen und Abschreibung"
        lead="Was eine Anlage kostet, zählt nicht im Jahr des Kaufs auf einmal als Ausgabe, sondern verteilt über die Jahre, in denen sie genutzt wird. Der Anteil eines Jahres ist die Abschreibung."
      />
    </>
  )

  if (wirtschaftsgueter.isPending || stammdaten.isPending) {
    return (
      <>
        {kopf}
        <Loading className="mt-8">Das Anlagenverzeichnis wird geladen …</Loading>
      </>
    )
  }

  if (wirtschaftsgueter.isError || stammdaten.isError) {
    return (
      <>
        {kopf}
        <Notice kind="error" className="mt-8">
          Das Anlagenverzeichnis konnte nicht geladen werden. Bitte die Seite neu laden.
        </Notice>
      </>
    )
  }

  const zeilen = registerFuer(wirtschaftsgueter.data, jahr)
  const summen = summenVon(zeilen)
  const bald = endetBald(zeilen, jahr)
  const anlagen = new Map(stammdaten.data.anlagen.map((anlage) => [anlage.id, anlage]))
  const partner = new Map(stammdaten.data.partner.map((entry) => [entry.id, entry]))
  const offen = offenId ? wirtschaftsgueter.data.find((entry) => entry.id === offenId) : undefined

  // With exactly one, the figure opens its plan; several are only named in the line below it.
  const einzigesBald = bald.length === 1 ? bald[0] : undefined

  return (
    <>
      {kopf}

      {offenId && !offen ? (
        <Notice kind="warning" className="mt-6">
          Das gewählte Wirtschaftsgut gibt es in diesem Anlagenverzeichnis nicht.
        </Notice>
      ) : null}

      <div className="mt-8 grid gap-3 sm:grid-cols-3">
        <Stat
          label={`Abschreibung ${jahr}`}
          amount={summen.afa}
          sub={`Geht als Ausgabe in die Gewinnermittlung ${jahr}.`}
          onOpen={() => summeOeffnen('afa')}
        />
        <Stat
          label={`Buchwert Ende ${jahr}`}
          amount={summen.buchwertEnde}
          sub="Was die Anlagen am 31.12. laut Plan noch wert sind."
          onOpen={() => summeOeffnen('buchwert')}
        />
        <Stat
          label="Endet bald"
          value={bald.length === 0 ? 'Nichts' : bald.length === 1 ? '1 Wirtschaftsgut' : `${bald.length} Wirtschaftsgüter`}
          sub={
            bald.length === 0
              ? `Keine Abschreibung endet ${jahr} oder ${jahr + 1}.`
              : bald.map((zeile) => `${zeile.wirtschaftsgut.bezeichnung}: letzte Abschreibung ${zeile.endJahr}`).join(' · ')
          }
          onOpen={einzigesBald ? () => oeffnen(einzigesBald.wirtschaftsgut.id) : undefined}
          openHint="Plan anzeigen"
        />
      </div>

      <Section
        title={`Anlagenverzeichnis ${jahr}`}
        lead="Eine Zeile je Wirtschaftsgut – so wie auf dem Blatt. Eine Zeile öffnen zeigt den Plan über alle Jahre."
      >
        <div ref={register}>
          <DataTable
            caption={`Anlagenverzeichnis ${jahr}`}
            // Dense like the printed sheet, so that the name keeps its width beside six figures.
            dense
            columns={spalten(jahr, summen, zeilen.length, partner)}
            rows={zeilen}
            rowKey={(zeile) => zeile.wirtschaftsgut.id}
            onOpen={(zeile) => oeffnen(zeile.wirtschaftsgut.id)}
            current={offen?.id}
            empty={`${jahr} war noch kein Wirtschaftsgut in Betrieb.`}
          />
        </div>
        <Begriffe />
      </Section>

      {summe ? (
        <SummeDialog
          {...summeTexte(summe, jahr)}
          posten={postenFuer(summe, zeilen)}
          onOpen={(zeile) => oeffnen(zeile.wirtschaftsgut.id)}
          onClose={summeSchliessen}
        />
      ) : null}

      {offen ? (
        <WirtschaftsgutDialog
          wirtschaftsgut={offen}
          anlage={anlagen.get(offen.anlageId)}
          lieferant={partner.get(offen.lieferantId)}
          jahr={jahr}
          onClose={schliessen}
        />
      ) : null}
    </>
  )
}

function spalten(jahr: number, summen: RegisterSummen, anzahl: number, partner: ReadonlyMap<string, Partner>): Column<RegisterZeile>[] {
  // Fully depreciated lines stay on the sheet, but quiet.
  const leise = (zeile: RegisterZeile) => (zeile.verlauf === 'abgeschrieben' ? 'text-ink-muted' : undefined)
  const betrag = (zeile: RegisterZeile, value: number) => <Amount value={value} className={leise(zeile)} />

  return [
    {
      key: 'bezeichnung',
      header: (
        <span className="grid">
          <span>Bezeichnung</span>
          <span className="max-sm:hidden">Lieferant</span>
        </span>
      ),
      cell: (zeile) => <Bezeichnung zeile={zeile} jahr={jahr} lieferant={partner.get(zeile.wirtschaftsgut.lieferantId)} />,
      footer: (
        <>
          Summe<span className="max-sm:hidden">, {anzahl === 1 ? '1 Wirtschaftsgut' : `${anzahl} Wirtschaftsgüter`}</span>
        </>
      ),
    },
    {
      // Two columns of the sheet in one, as two lines: the register needs the width for amounts.
      key: 'inbetriebnahme',
      header: <ZweiZeilen first="In Betrieb seit" second="Nutzungsdauer" />,
      hideOnPhone: true,
      cell: (zeile) => (
        <span className={cx('grid gap-0.5', leise(zeile))}>
          <span className="tabular-nums">{formatDate(zeile.wirtschaftsgut.inbetriebnahme)}</span>
          <span className="text-sm text-ink-muted">{jahre(zeile.wirtschaftsgut.nutzungsdauerJahre)}</span>
        </span>
      ),
    },
    {
      key: 'anschaffungskosten',
      header: <ZweiZeilen first="Anschaffungs-" second="kosten" label="Anschaffungskosten" />,
      align: 'right',
      hideOnPhone: true,
      cell: (zeile) => betrag(zeile, zeile.wirtschaftsgut.anschaffungskosten),
      footer: <Amount value={summen.anschaffungskosten} />,
    },
    {
      key: 'buchwertBeginn',
      header: <ZweiZeilen first="Buchwert" second="1.1." />,
      align: 'right',
      hideOnPhone: true,
      cell: (zeile) => betrag(zeile, zeile.buchwertBeginn),
      footer: <Amount value={summen.buchwertBeginn} />,
    },
    {
      key: 'zugang',
      header: <ZweiZeilen first="Zugang" second={String(jahr)} />,
      align: 'right',
      hideOnPhone: true,
      cell: (zeile) =>
        zeile.zugang === 0 ? (
          <span className="text-ink-muted">
            <span aria-hidden="true">–</span>
            <span className="sr-only">kein Zugang</span>
          </span>
        ) : (
          betrag(zeile, zeile.zugang)
        ),
      footer: <Amount value={summen.zugang} />,
    },
    {
      key: 'afa',
      header: <ZweiZeilen first="Abschreibung" second={String(jahr)} />,
      align: 'right',
      cell: (zeile) => betrag(zeile, zeile.afa),
      footer: <Amount value={summen.afa} />,
    },
    {
      key: 'buchwertEnde',
      header: <ZweiZeilen first="Buchwert" second="31.12." />,
      align: 'right',
      cell: (zeile) => betrag(zeile, zeile.buchwertEnde),
      footer: <Amount value={summen.buchwertEnde} />,
    },
  ]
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

function jahre(anzahl: number): string {
  return anzahl === 1 ? '1 Jahr' : `${anzahl} Jahre`
}

function Bezeichnung({ zeile, jahr, lieferant }: { zeile: RegisterZeile; jahr: number; lieferant?: Partner }) {
  const { wirtschaftsgut } = zeile
  const abgeschrieben = zeile.verlauf === 'abgeschrieben'
  return (
    // data-wirtschaftsgut lets the page find the row again to put the focus back on it.
    <span className="grid justify-items-start gap-1" data-wirtschaftsgut={wirtschaftsgut.id}>
      {/* Long German words may break, so that two amounts fit beside the name on a phone. */}
      <span className={cx('hyphens-auto [overflow-wrap:anywhere]', abgeschrieben ? 'text-ink-muted' : 'font-semibold')}>{wirtschaftsgut.bezeichnung}</span>
      <span className="text-sm text-ink-muted max-sm:hidden">{lieferant?.name ?? 'Lieferant unbekannt'}</span>
      {/* On a phone only the essentials: the supplier stays in the opened Wirtschaftsgut. */}
      <span className="text-sm text-ink-muted sm:hidden">
        {abgeschrieben
          ? `Abgeschrieben seit Ende ${zeile.endJahr}`
          : `seit ${formatDate(wirtschaftsgut.inbetriebnahme)}, ${jahre(wirtschaftsgut.nutzungsdauerJahre)}`}
      </span>
      {zeile.verlauf === 'endet' ? <Badge tone="accent">Endet {jahr}</Badge> : null}
      {abgeschrieben ? (
        // On a phone the line above says it; the badge would not leave room for the amounts.
        <span className="max-sm:hidden">
          <Badge>Abgeschrieben</Badge>
        </span>
      ) : null}
    </span>
  )
}

function summeTexte(summe: Summe, jahr: number): { title: string; description: string } {
  return summe === 'afa'
    ? { title: `Abschreibung ${jahr}`, description: `Was jedes Wirtschaftsgut ${jahr} zur Abschreibung beiträgt. Die Summe geht als Ausgabe in die Gewinnermittlung.` }
    : { title: `Buchwert Ende ${jahr}`, description: `Was jedes Wirtschaftsgut am 31.12.${jahr} laut Plan noch wert ist. Fertig abgeschriebene stehen mit ${formatEuro(0)} nicht in der Liste.` }
}

function postenFuer(summe: Summe, zeilen: readonly RegisterZeile[]): SummePosten[] {
  return zeilen
    .map((zeile) => ({ zeile, betrag: summe === 'afa' ? zeile.afa : zeile.buchwertEnde }))
    .filter((entry) => entry.betrag !== 0)
}

/** The few words of the sheet that need one sentence each, right below it. */
function Begriffe() {
  return (
    <dl className="mt-6 grid max-w-4xl gap-x-8 gap-y-4 text-sm sm:grid-cols-2">
      <Begriff term="Wirtschaftsgut">Ein Teil einer Anlage, das für sich abgeschrieben wird, etwa die Module oder der Wechselrichter.</Begriff>
      <Begriff term="Buchwert">Anschaffungskosten weniger allem, was bisher abgeschrieben wurde: was das Wirtschaftsgut laut Plan noch wert ist.</Begriff>
      <Begriff term="Nutzungsdauer">So viele Jahre wird das Wirtschaftsgut voraussichtlich genutzt – und so lange abgeschrieben.</Begriff>
      <Begriff term="Zugang">Im Jahr der Inbetriebnahme kommen die Anschaffungskosten neu ins Verzeichnis.</Begriff>
      <Begriff term="Halbjahresregel">
        Geht etwas erst in der zweiten Jahreshälfte in Betrieb, zählt im ersten Jahr nur die halbe Jahresabschreibung; der Plan läuft dafür ein Jahr länger.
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
