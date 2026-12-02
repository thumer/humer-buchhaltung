import { useQuery } from '@tanstack/react-query'
import { getRouteApi, Link, useNavigate } from '@tanstack/react-router'
import { ChevronLeft } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { bankzeileQuery, useBuchungAusZeile, type Bankbewegung } from '../api/bank.ts'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import { useMandantId } from '../app/mandantContext.ts'
import { BuchungForm } from '../prototype/buchung/BuchungForm.tsx'
import { heuteEcht, useEchteStammdaten, useGemeldeteZeitraeume, zuApiEingabe } from '../prototype/buchung/echteDaten.ts'
import type { BuchungEingabe } from '../prototype/model.ts'
import { Card, PageHeader, SplitView, Amount } from '../ui/Layout.tsx'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { CheckField } from '../ui/Field.tsx'
import { formatDate, formatEuro } from '../ui/format.ts'
import { useToast } from '../ui/Toast.tsx'
import { eingabeAusBank, kurzText, richtung, teileListe } from './texte.ts'

// A Buchung entered by hand for a bank line, in the full Buchung form: when the prepared Vorschlag lacks something or
// should be checked field by field. Saving books it – confirmed by the signed-in person, paid on the line's day through
// the bank – and assigns the line to it in one step.

const route = getRouteApi('/m/$mandantId/bank/zeile/$bewegungId/buchung')

const lead = 'Was auf dem Beleg steht. Bezahlt ist die Buchung am Tag der Bankzeile über die Bank; gespeichert ist sie gebucht und die Zeile zugeordnet.'

export function BankBuchungPage() {
  const { bewegungId } = route.useParams()
  return <ZeileLaden key={bewegungId} bewegungId={bewegungId} />
}

function Kopf({ kontoId }: { kontoId?: string }) {
  const mandantId = useMandantId()
  return (
    <>
      <p className="no-print mb-3">
        <Link
          to="/m/$mandantId/bank"
          params={{ mandantId }}
          search={kontoId ? { konto: kontoId } : {}}
          className="-ml-1 inline-flex min-h-11 items-center gap-1 rounded-control pr-2 no-underline hover:underline"
        >
          <ChevronLeft aria-hidden="true" className="size-5" />
          Bank
        </Link>
      </p>
      <PageHeader title="Buchung zur Bankzeile" lead={lead} />
    </>
  )
}

function ZeileLaden({ bewegungId }: { bewegungId: string }) {
  const mandantId = useMandantId()
  const zeile = useQuery({ ...bankzeileQuery(mandantId, bewegungId), retry: false })

  if (zeile.isPending) {
    return (
      <>
        <Kopf />
        <Loading className="mt-8" />
      </>
    )
  }
  if (!zeile.data) {
    return (
      <>
        <Kopf />
        <Notice kind="error" className="mt-8">
          {zeile.error instanceof ApiError && zeile.error.status === 404
            ? 'Diese Bankzeile gibt es in diesem Mandanten nicht (mehr).'
            : errorText(zeile.error, 'Die Bankzeile konnte nicht geladen werden. Bitte die Seite neu laden.')}
        </Notice>
      </>
    )
  }
  if (zeile.data.stand !== 'Offen') {
    return (
      <>
        <Kopf kontoId={zeile.data.bankkontoId} />
        <Notice className="mt-8">Diese Bankzeile ist schon geklärt. Auf der Seite „Bank“ steht, womit; dort lässt sich das auch zurücknehmen.</Notice>
      </>
    )
  }
  return <Formular zeile={zeile.data} />
}

function Formular({ zeile }: { zeile: Bankbewegung }) {
  const mandantId = useMandantId()
  const navigate = useNavigate()
  const toast = useToast()
  const jahr = Number(zeile.buchungsdatum.slice(0, 4))
  const stammdaten = useEchteStammdaten(mandantId, jahr)
  const meldezeitraeume = useGemeldeteZeitraeume(mandantId, [jahr, Number(heuteEcht().slice(0, 4))])
  const buchen = useBuchungAusZeile(mandantId)
  const [merken, setMerken] = useState(false)
  const neueBuchung = zeile.vorschlaege.find((vorschlag) => vorschlag.art === 'NeueBuchung')?.neueBuchung ?? null
  // Read once: the form keeps what is typed from here on.
  const [start] = useState(() => eingabeAusBank(neueBuchung?.eingabe ?? null, zeile))

  const zurueck = () => void navigate({ to: '/m/$mandantId/bank', params: { mandantId }, search: { konto: zeile.bankkontoId } })

  async function speichern(eingabe: BuchungEingabe, _weise: unknown, { trotzdemSpeichern }: { trotzdemSpeichern: boolean }) {
    // A refusal goes back to the form as it came, so that it shows the sentences at their fields.
    await buchen.mutateAsync({
      id: zeile.id,
      version: zeile.version,
      buchung: zuApiEingabe({ ...eingabe, zahlungsdatum: zeile.buchungsdatum, zahlungsweg: 'Bank', herkunft: 'Bank' }, { trotzdemSpeichern }),
      merken,
    })
    toast({ text: `${eingabe.art} gebucht und der Bankzeile vom ${formatDate(zeile.buchungsdatum)} über ${formatEuro(zeile.betrag)} zugeordnet.` })
    zurueck()
  }

  let inhalt: ReactNode
  if (stammdaten.isPending) inhalt = <Loading />
  else if (stammdaten.ohneRegelwerk) inhalt = <Notice>Für {jahr} gibt es noch kein Regelwerk mit Steuerschlüsseln. Die Buchung lässt sich erst erfassen, wenn es da ist.</Notice>
  else if (!stammdaten.data)
    inhalt = <Notice kind="error">{errorText(stammdaten.error, 'Die Stammdaten konnten nicht geladen werden. Bitte die Seite neu laden.')}</Notice>
  else
    inhalt = (
      <div className="grid gap-5">
        <CheckField
          label="Regel merken"
          hint="Künftige Zeilen mit derselben IBAN, demselben Namen oder Text schlagen diesen Partner und diese Kategorie vor."
          checked={merken}
          onChange={(event) => setMerken(event.target.checked)}
        />
        <BuchungForm
          initial={start}
          stammdaten={stammdaten.data}
          regelwerkJahr={jahr}
          betraegeLautBeleg={false}
          meldezeitraeume={meldezeitraeume}
          istbesteuerung
          autoFocus
          dublettenHinweise={{ mandantId }}
          submitLabel="Buchen und zuordnen"
          onSubmit={speichern}
          onCancel={zurueck}
        />
      </div>
    )

  return (
    <>
      <Kopf kontoId={zeile.bankkontoId} />
      {neueBuchung && neueBuchung.herkunft.length > 0 ? (
        <Notice className="mt-6">
          {neueBuchung.herkunft.map((satz) => (
            <span key={satz} className="block">
              {satz}
            </span>
          ))}
        </Notice>
      ) : null}
      <div className="mt-8">
        <SplitView ratio="2:3" first={<ZeileKarte zeile={zeile} />} second={inhalt} />
      </div>
    </>
  )
}

/** The bank line beside the form: what the bank says about the payment. */
function ZeileKarte({ zeile }: { zeile: Bankbewegung }) {
  const teile = teileListe(zeile.teile)
  return (
    <Card className="grid gap-3 p-5">
      <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
        <span className="text-ink-muted tabular-nums">{formatDate(zeile.buchungsdatum)}</span>
        <span className="grid justify-items-end">
          <Amount value={zeile.betrag} className="text-xl font-semibold" />
          <span className="text-sm text-ink-muted">{richtung(zeile.betrag)}</span>
        </span>
      </div>
      <p className="font-semibold [overflow-wrap:anywhere]">{kurzText(zeile)}</p>
      {teile.length > 0 ? (
        <dl className="grid grid-cols-[auto_minmax(0,1fr)] gap-x-4 gap-y-1 text-sm">
          {teile.map((teil) => (
            <div key={teil.label} className="contents">
              <dt className="text-ink-muted">{teil.label}</dt>
              <dd className="[overflow-wrap:anywhere]">{teil.wert}</dd>
            </div>
          ))}
        </dl>
      ) : (
        <p className="text-sm [overflow-wrap:anywhere]">{zeile.text}</p>
      )}
    </Card>
  )
}
