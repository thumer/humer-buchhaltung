import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useLocation, useNavigate, useParams, useSearch } from '@tanstack/react-router'
import { ChevronLeft } from 'lucide-react'
import { useEffect, useRef, useState, type ReactNode } from 'react'
import { bankKeys } from '../../api/bank.ts'
import { belegeDerBuchungQuery, belegeKeys, belegQuery as echterBelegQuery, useLinkBeleg, useUnlinkBeleg } from '../../api/belege.ts'
import {
  buchungenKeys,
  buchungQuery,
  deleteBuchung,
  istDoppelterBeleg,
  useCreateBuchung,
  useStornoBuchung,
  useUpdateBuchung,
  type BuchungView as ApiBuchungView,
} from '../../api/buchungen.ts'
import { stammdatenKey } from '../../api/stammdaten.ts'
import { ApiError } from '../../api/client.ts'
import { errorText } from '../../api/queries.ts'
import { buchungAusVorlageQuery } from '../../api/vorlagen.ts'
import { ohneVorschlagSaetze, useConfirmVorschlaege, useUnconfirmVorschlaege, vorschlagQuery, type VorschlagView } from '../../api/vorschlaege.ts'
import { NotFoundPage } from '../../app/AppShell.tsx'
import { lohnzettelName } from '../../belege/belegTexte.ts'
import { useJahr, useMandantId } from '../../app/mandantContext.ts'
import { Button } from '../../ui/Button.tsx'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import { formatDate, formatEuro } from '../../ui/format.ts'
import { Amount, PageHeader, SplitView, WidePage } from '../../ui/Layout.tsx'
import { useToast } from '../../ui/Toast.tsx'
import { BelegeDerBuchung } from '../buchung/BelegeDerBuchung.tsx'
import { BuchungForm, type SpeicherWeise } from '../buchung/BuchungForm.tsx'
import { eingabeAusVorlage, heuteEcht, useEchteStammdaten, useGemeldeteZeitraeume, zuApiEingabe, zuBuchung, type EchteBuchung } from '../buchung/echteDaten.ts'
import { buchungHerkunft } from '../buchung/herkunftTexte.ts'
import { LoeschenDialog, loeschTitel } from '../buchung/LoeschenDialog.tsx'
import { betragSatz, zurBestehendenBuchung, type Zusammenlegen } from '../buchung/SchonGebucht.tsx'
import { StornoDialog } from '../buchung/StornoDialog.tsx'
import { Zahlung } from '../buchung/Zahlung.tsx'
import { bruttoVon } from '../buchung/zahlungRegeln.ts'
import { useBuchungZuruecknehmen } from '../buchung/useBuchungZuruecknehmen.ts'
import { useFokusDanach } from '../buchung/useFokusDanach.ts'
import { jahrVon, meldezeitraumIdVon, summeBuchung } from '../calc.ts'
import { StatusBadge } from '../components/StatusBadge.tsx'
import { gesperrtText, herkuenfte, titelVon } from './eingang/vorgang.ts'
import { useVorschlagZusammenlegen, zusammenMeldung, zusammenSatz } from './eingang/zusammenlegen.ts'
import type { BuchungArt, BuchungEingabe } from '../model.ts'
import { prototypRoutes } from '../routes.ts'

/**
 * Entering a Buchung by hand (buchungen/neu: empty, as Einnahme, from a Vorlage, also for a missing
 * period, or with a Beleg that waits in the Belegprüfung) and looking at, changing or cancelling an
 * existing one (buchungen/<ID>), each with its Belege beside the form. Everything is read and
 * written through the server, also a Vorschlag of the Eingang (`?vorgang=`): saving confirms it.
 */
export function BuchungFormPage() {
  const { buchungId } = useParams({ strict: false })
  const search = useSearch({ strict: false })

  return (
    <>
      {buchungId ? (
        <BestehendeBuchung key={buchungId} buchungId={buchungId} />
      ) : search.vorgang ? (
        <AusDemEingang key={search.vorgang} vorgangId={search.vorgang} />
      ) : (
        // A new start (another Vorlage or Beleg in the address) begins with a fresh form.
        <NeueBuchung key={[search.vorlage, search.leistungsdatum, search.beleg, search.art].join('|')} />
      )}
    </>
  )
}

function ZurueckZu({ eingang }: { eingang?: string }) {
  const mandantId = useMandantId()
  const klassen = '-ml-1 inline-flex min-h-11 items-center gap-1 rounded-control pr-2 no-underline hover:underline'
  return (
    <p className="no-print mb-3">
      {eingang ? (
        <Link to="/m/$mandantId/eingang" params={{ mandantId }} search={{ vorgang: eingang }} className={klassen}>
          <ChevronLeft aria-hidden="true" className="size-5" />
          Eingang
        </Link>
      ) : (
        <Link to="/m/$mandantId/buchungen" params={{ mandantId }} className={klassen}>
          <ChevronLeft aria-hidden="true" className="size-5" />
          Buchungen
        </Link>
      )}
    </p>
  )
}

function leereEingabe(art: BuchungArt): BuchungEingabe {
  return { art, partnerId: '', belegnummer: '', belegdatum: heuteEcht(), zahlungsweg: 'Bank', herkunft: 'Manuell', positionen: [] }
}

/** For a pile of receipts: what usually stays the same from one to the next. */
function naechsteEingabe(vorige: BuchungEingabe): BuchungEingabe {
  return { ...leereEingabe(vorige.art), belegdatum: vorige.belegdatum, zahlungsdatum: vorige.zahlungsdatum, zahlungsweg: vorige.zahlungsweg, anlageId: vorige.anlageId }
}

/** Into the list, at the year and quarter of the server's Stichtag, with the Buchung marked. */
function useZurListe() {
  const mandantId = useMandantId()
  const navigate = useNavigate()
  return (buchung: Pick<EchteBuchung, 'id' | 'stichtag'>) => {
    void navigate({
      to: '/m/$mandantId/buchungen',
      params: { mandantId },
      search: { jahr: jahrVon(buchung.stichtag), zeitraum: meldezeitraumIdVon(buchung.stichtag), markiert: buchung.id },
    })
  }
}

function Kopf({ lead, eingang }: { lead: ReactNode; eingang?: string }) {
  return (
    <>
      <ZurueckZu eingang={eingang} />
      <PageHeader title={eingang ? 'Vorschlag bestätigen' : 'Buchung erfassen'} lead={lead} />
    </>
  )
}

const leadNeu = 'Was auf dem Beleg steht. Meist genügt der Bruttobetrag – Netto und Steuer rechnen sich selbst.'

function Laedt({ lead, eingang }: { lead: ReactNode; eingang?: string }) {
  return (
    <>
      <Kopf lead={lead} eingang={eingang} />
      <Loading className="mt-8" />
    </>
  )
}

// --- New ----------------------------------------------------------------------------------------

/**
 * Loads what the new Buchung starts from – the Vorlage prepared by the server, a Beleg named in the
 * address – and says in a calm sentence what became of it.
 */
function NeueBuchung({ hinweis }: { hinweis?: ReactNode }) {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const search = prototypRoutes.buchungNeu.useSearch()

  const vorlage = useQuery({ ...buchungAusVorlageQuery(mandantId, search.vorlage ?? '', search.leistungsdatum), enabled: search.vorlage !== undefined, retry: false })
  const beleg = useQuery({ ...echterBelegQuery(mandantId, search.beleg ?? ''), enabled: search.beleg !== undefined, retry: false })
  // The Steuerschlüssel of the year the Vorlage's amounts were split by; otherwise of the year chosen above.
  const regelJahr = vorlage.data?.jahr ?? jahr
  const stammdaten = useEchteStammdaten(mandantId, regelJahr)

  if (stammdaten.isPending || (search.vorlage !== undefined && vorlage.isPending) || (search.beleg !== undefined && beleg.isPending)) return <Laedt lead={leadNeu} />
  if (stammdaten.ohneRegelwerk) {
    return (
      <>
        <Kopf lead={leadNeu} />
        <Notice className="mt-8">Für {regelJahr} gibt es noch kein Regelwerk mit Steuerschlüsseln. Bitte oben ein anderes Jahr wählen.</Notice>
      </>
    )
  }
  if (!stammdaten.data) {
    return (
      <>
        <Kopf lead={leadNeu} />
        <Notice kind="error" className="mt-8">
          {errorText(stammdaten.error, 'Die Stammdaten konnten nicht geladen werden. Bitte die Seite neu laden.')}
        </Notice>
      </>
    )
  }

  const hinweise: ReactNode[] = hinweis ? [hinweis] : []
  if (search.vorlage && vorlage.data) {
    const { bezeichnung, buchung, steuerschluesselBekannt } = vorlage.data
    hinweise.push(
      `Aus der Vorlage „${bezeichnung}“${buchung.leistungsdatum ? `, für die Leistung bis ${formatDate(buchung.leistungsdatum)}` : ''}. Betrag und Datum bitte mit dem Beleg vergleichen und die Belegnummer ergänzen; ein anderer Betrag wird beim Tippen neu aufgeteilt.`,
    )
    if (!steuerschluesselBekannt) {
      hinweise.push(`Den Steuerschlüssel der Vorlage gibt es im Regelwerk ${regelJahr} nicht. Bitte einen wählen; der Betrag wird dann aufgeteilt.`)
    }
  } else if (search.vorlage) {
    hinweise.push(
      vorlage.error instanceof ApiError && vorlage.error.status === 404
        ? 'Diese Vorlage gibt es nicht (mehr). Das Formular beginnt leer.'
        : `${errorText(vorlage.error, 'Die Vorlage ließ sich nicht laden.')} Das Formular beginnt leer.`,
    )
  }
  const belegWartet = beleg.data?.zustand === 'Offen'
  if (search.beleg && !beleg.data) hinweise.push('Diesen Beleg gibt es nicht (mehr). Das Formular beginnt ohne ihn.')
  if (beleg.data?.zustand === 'Zugeordnet' && beleg.data.buchungId) {
    hinweise.push(
      <>
        Dieser Beleg gehört schon zu einer Buchung; das Formular beginnt deshalb ohne ihn.{' '}
        <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: beleg.data.buchungId }}>
          Zur Buchung
        </Link>
      </>,
    )
  }
  if (beleg.data?.zustand === 'Zugeordnet' && beleg.data.lohnzettel) {
    const lohnzettel = beleg.data.lohnzettel
    hinweise.push(
      <>
        Dieser Beleg ist das PDF zum {lohnzettelName(lohnzettel)} und wird nicht gebucht; das Formular beginnt deshalb ohne ihn.{' '}
        <Link to="/m/$mandantId/lohnzettel" params={{ mandantId }} search={{ jahr: lohnzettel.jahr }}>
          Zu den Lohnzetteln {lohnzettel.jahr}
        </Link>
      </>,
    )
  }
  if (beleg.data?.zustand === 'Verworfen') hinweise.push('Dieser Beleg ist verworfen; das Formular beginnt deshalb ohne ihn. In der Belegprüfung lässt er sich wiederherstellen.')

  const art = search.art ?? 'Ausgabe'
  return (
    <NeueBuchungFormular
      start={vorlage.data ? eingabeAusVorlage(vorlage.data) : leereEingabe(art)}
      ausVorlage={vorlage.data !== undefined}
      startBelege={belegWartet && beleg.data ? [beleg.data.id] : []}
      stammdaten={stammdaten.data}
      regelJahr={regelJahr}
      hinweise={hinweise}
    />
  )
}

function NeueBuchungFormular({
  start,
  ausVorlage,
  startBelege,
  stammdaten,
  regelJahr,
  hinweise,
}: {
  start: BuchungEingabe
  ausVorlage: boolean
  startBelege: string[]
  stammdaten: NonNullable<ReturnType<typeof useEchteStammdaten>['data']>
  regelJahr: number
  hinweise: ReactNode[]
}) {
  const mandantId = useMandantId()
  const search = prototypRoutes.buchungNeu.useSearch()
  const navigate = useNavigate()
  const toast = useToast()
  const zurListe = useZurListe()
  const meldezeitraeume = useGemeldeteZeitraeume(mandantId, [jahrVon(heuteEcht()), regelJahr])
  const create = useCreateBuchung(mandantId)
  const zuruecknehmen = useBuchungZuruecknehmen(mandantId)
  const link = useLinkBeleg(mandantId)
  const unlink = useUnlinkBeleg(mandantId)
  const queryClient = useQueryClient()

  // After „Speichern und nächste erfassen“ the next form starts from what stays the same, without Belege.
  const [folge, setFolge] = useState<{ nummer: number; eingabe: BuchungEingabe } | null>(null)
  const [belegIds, setBelegIds] = useState<string[]>(startBelege)

  function partnerName(eingabe: BuchungEingabe) {
    return stammdaten.partner.find((entry) => entry.id === eingabe.partnerId)?.name ?? ''
  }

  /**
   * „Gehört zusammen“ after saving stopped: nothing is created. Belege attached here go to the existing Buchung (the call of
   * „Zu bestehender Buchung legen“), then it opens; without Belege it just opens.
   */
  const zusammen: Zusammenlegen =
    belegIds.length === 0
      ? zurBestehendenBuchung((buchungId) => navigate({ to: '/m/$mandantId/buchungen/$buchungId', params: { mandantId, buchungId } }))
      : {
          satz: (treffer, neu) =>
            `${belegIds.length === 1 ? 'Der Beleg kommt' : `Die ${belegIds.length} Belege kommen`} zur bestehenden Buchung ${treffer.buchung.belegnummer} von ${treffer.buchung.partnerName}, die sich dann öffnet; es entsteht keine zweite Buchung. Was im Formular steht, wird verworfen.${betragSatz(treffer, neu)}`,
          ausfuehren: async (treffer) => {
            const gelegt: string[] = []
            try {
              for (const belegId of belegIds) {
                await link.mutateAsync({ belegId, buchungId: treffer.buchung.id })
                gelegt.push(belegId)
              }
            } catch (error) {
              // Those laid already stay with the Buchung; the form keeps the rest.
              if (gelegt.length > 0) setBelegIds((alt) => alt.filter((id) => !gelegt.includes(id)))
              throw error
            }
            await queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) })
            toast({
              text: `${gelegt.length === 1 ? 'Beleg' : `${gelegt.length} Belege`} zur Buchung ${treffer.buchung.belegnummer} von ${treffer.buchung.partnerName} gelegt.`,
              undo: () =>
                void Promise.all(gelegt.map((belegId) => unlink.mutateAsync(belegId)))
                  .then(() => queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) }))
                  .then(() => toast({ text: 'Rückgängig gemacht – der Beleg wartet wieder in der Belegprüfung.' }))
                  .catch((error: unknown) => toast({ text: errorText(error) })),
            })
            await navigate({ to: '/m/$mandantId/buchungen/$buchungId', params: { mandantId, buchungId: treffer.buchung.id } })
          },
        }

  async function speichern(eingabe: BuchungEingabe, weise: SpeicherWeise, { trotzdemSpeichern }: { trotzdemSpeichern: boolean }) {
    const gespeichert = await create.mutateAsync(zuApiEingabe(eingabe, { trotzdemSpeichern, belegIds }))
    const belege = gespeichert.belegIds.length
    toast({
      text: `${eingabe.art} gespeichert: ${partnerName(eingabe)}, ${formatEuro(summeBuchung(zuBuchung(gespeichert)).brutto)}${belege === 1 ? ', mit Beleg' : belege > 1 ? `, mit ${belege} Belegen` : ''}.`,
      undo: () => void zuruecknehmen(gespeichert).catch((error: unknown) => toast({ text: errorText(error) })),
    })

    if (weise === 'weiter') {
      setBelegIds([])
      if (search.vorlage || search.beleg) await navigate({ to: '/m/$mandantId/buchungen/neu', params: { mandantId }, search: { art: eingabe.art }, replace: true })
      else setFolge((vorher) => ({ nummer: (vorher?.nummer ?? 0) + 1, eingabe: naechsteEingabe(eingabe) }))
      return
    }
    zurListe(zuBuchung(gespeichert))
  }

  const mitBeleg = belegIds.length > 0
  return (
    <WidePage wide={mitBeleg}>
      <Kopf lead={leadNeu} />
      {hinweise.length > 0 && !folge ? (
        <div className="mt-6 grid gap-2">
          {hinweise.map((text, index) => (
            <Notice key={index}>{text}</Notice>
          ))}
        </div>
      ) : null}
      <div className="mt-8">
        <SplitView
          ratio={mitBeleg ? '1:1' : '2:3'}
          first={<BelegeDerBuchung key={folge?.nummer ?? 0} art="neu" mandantId={mandantId} belegIds={belegIds} onBelegIdsChange={setBelegIds} />}
          second={
            <BuchungForm
              key={folge?.nummer ?? 0}
              initial={folge ? folge.eingabe : start}
              stammdaten={stammdaten}
              regelwerkJahr={regelJahr}
              betraegeLautBeleg={!ausVorlage || folge !== null}
              meldezeitraeume={meldezeitraeume}
              istbesteuerung
              autoFocus
              dublettenHinweise={{ mandantId, hatBeleg: belegIds.length > 0, herkunft: 'von Hand' }}
              zusammen={zusammen}
              submitLabel="Speichern"
              weiterLabel="Speichern und nächste erfassen"
              onSubmit={speichern}
              onCancel={() => void navigate({ to: '/m/$mandantId/buchungen', params: { mandantId } })}
            />
          }
        />
      </div>
    </WidePage>
  )
}

// --- From the Eingang ---------------------------------------------------------------------------

/** Opens an open Vorschlag of the Eingang; one that is confirmed, rejected or gone starts an empty form with a hint. */
function AusDemEingang({ vorgangId }: { vorgangId: string }) {
  const mandantId = useMandantId()
  const vorschlag = useQuery({ ...vorschlagQuery(mandantId, vorgangId), retry: false })

  if (vorschlag.isPending) return <Laedt lead={leadNeu} eingang={vorgangId} />
  if (vorschlag.data) return <VorschlagBestaetigen vorschlag={vorschlag.data} />

  const hinweis =
    vorschlag.error instanceof ApiError && vorschlag.error.status === 404 ? (
      <>
        Dieser Vorschlag wartet nicht mehr im Eingang: Er ist schon bestätigt oder abgelehnt. Das Formular beginnt leer.{' '}
        <Link to="/m/$mandantId/eingang" params={{ mandantId }}>
          Zum Eingang
        </Link>
      </>
    ) : (
      `${errorText(vorschlag.error, 'Der Vorschlag ließ sich nicht laden.')} Das Formular beginnt leer.`
    )
  return <NeueBuchung hinweis={hinweis} />
}

/**
 * A Vorschlag of the Eingang in the full form, with its Belege beside it. Saving confirms it with
 * what the form holds, checked by the server like any Buchung entered by hand; afterwards the
 * Eingang shows the next one, and „Rückgängig“ makes it a Vorschlag again.
 */
function VorschlagBestaetigen({ vorschlag }: { vorschlag: VorschlagView }) {
  const mandantId = useMandantId()
  const navigate = useNavigate()
  const toast = useToast()
  const buchung = vorschlag.buchung
  const start = zuBuchung(buchung)
  const regelJahr = jahrVon(buchung.stichtag)
  const stammdaten = useEchteStammdaten(mandantId, regelJahr)
  const meldezeitraeume = useGemeldeteZeitraeume(mandantId, [jahrVon(heuteEcht()), regelJahr])
  const belege = useQuery(belegeDerBuchungQuery(mandantId, buchung.id))
  const confirm = useConfirmVorschlaege(mandantId)
  const unconfirm = useUnconfirmVorschlaege(mandantId)
  const zusammenlegen = useVorschlagZusammenlegen(mandantId)

  /**
   * „Gehört zusammen“ as in the Eingang: the Vorschlag is rejected and its Beleg or bank line goes to the existing Buchung.
   * Should carrying over fail, the page of the remaining step opens with the sentence.
   */
  const zusammen: Zusammenlegen = {
    satz: (treffer, neu) => zusammenSatz(vorschlag, treffer, neu),
    ausfuehren: async (treffer) => {
      const ergebnis = await zusammenlegen.ausfuehren(vorschlag, treffer)
      if (ergebnis.rest) {
        const { text, ziel } = ergebnis.rest
        toast({ text })
        if (ziel.art === 'bank') await navigate({ to: '/m/$mandantId/bank', params: { mandantId }, search: { konto: ziel.kontoId } })
        else await navigate({ to: '/m/$mandantId/belege', params: { mandantId }, search: { beleg: ziel.belegId } })
        return
      }
      toast({
        text: zusammenMeldung(titelVon(vorschlag), treffer, ergebnis),
        undo: () =>
          void zusammenlegen
            .rueckgaengig(ergebnis)
            .then((satz) => toast({ text: satz }))
            .catch((error: unknown) => toast({ text: errorText(error) })),
      })
      await navigate({ to: '/m/$mandantId/eingang', params: { mandantId } })
    },
  }

  const lead =`Vorschlag ${buchung.belegnummer} von ${buchung.partnerName}, mit allen Feldern. Gespeichert ist er gebucht.`
  if (stammdaten.isPending) return <Laedt lead={lead} eingang={buchung.id} />
  if (!stammdaten.data) {
    return (
      <>
        <Kopf lead={lead} eingang={buchung.id} />
        <Notice kind="error" className="mt-8">
          {errorText(stammdaten.error, 'Die Stammdaten konnten nicht geladen werden. Bitte die Seite neu laden.')}
        </Notice>
      </>
    )
  }

  async function bestaetigen(eingabe: BuchungEingabe, _weise: SpeicherWeise, { trotzdemSpeichern }: { trotzdemSpeichern: boolean }) {
    let gebucht: ApiBuchungView[]
    try {
      gebucht = await confirm.mutateAsync([{ id: buchung.id, version: buchung.version, buchung: zuApiEingabe(eingabe), trotzdemSpeichern }])
    } catch (error) {
      // A stop „schon gebucht“ goes to the form as it came: it opens the decision with the Buchungen the server names.
      if (istDoppelterBeleg(error)) throw error
      // The form shows the refusal at its fields; the sentence per Vorschlag would say it twice.
      throw ohneVorschlagSaetze(error)
    }
    toast({
      text: `${eingabe.art} gebucht: ${buchung.partnerName}, ${formatEuro(summeBuchung(eingabe).brutto)}.`,
      undo: () =>
        void unconfirm.mutateAsync(gebucht.map((entry) => ({ id: entry.id, version: entry.version }))).catch((error: unknown) => toast({ text: errorText(error) })),
    })
    await navigate({ to: '/m/$mandantId/eingang', params: { mandantId } })
  }

  const mitBeleg = (belege.data?.length ?? 0) > 0
  return (
    <WidePage wide={mitBeleg}>
      <Kopf lead={lead} eingang={buchung.id} />
      {buchung.gesperrt ? (
        <Notice kind="warning" className="mt-6">
          {gesperrtText(buchung)} Bitte das Datum prüfen, oder den Beleg auf der Seite „UVA“ als Nachtrag erfassen.
        </Notice>
      ) : null}
      <div className="mt-8">
        <SplitView
          ratio={mitBeleg ? '1:1' : '2:3'}
          first={<BelegeDerBuchung art="bestehend" mandantId={mandantId} buchungId={buchung.id} />}
          second={
            <BuchungForm
              initial={start}
              stammdaten={stammdaten.data}
              regelwerkJahr={regelJahr}
              meldezeitraeume={meldezeitraeume}
              istbesteuerung
              autoFocus
              dublettenHinweise={{
                mandantId,
                ausserBuchungId: buchung.id,
                hatBeleg: buchung.belegIds.length > 0,
                hatBankzeile: buchung.bankzeilen.length > 0,
                herkunft: `Vorschlag ${herkuenfte[buchung.herkunft].label}`,
              }}
              zusammen={zusammen}
              submitLabel="Bestätigen und buchen"
              onSubmit={bestaetigen}
              onCancel={() => void navigate({ to: '/m/$mandantId/eingang', params: { mandantId }, search: { vorgang: buchung.id } })}
            />
          }
        />
      </div>
    </WidePage>
  )
}
// --- Existing -----------------------------------------------------------------------------------

function BestehendeBuchung({ buchungId }: { buchungId: string }) {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const toast = useToast()
  const fokusDanach = useFokusDanach()
  const zurListe = useZurListe()
  const queryClient = useQueryClient()
  const statusHinweis = useRef<HTMLDivElement>(null)
  const [stornoOffen, setStornoOffen] = useState(false)
  const [loeschenOffen, setLoeschenOffen] = useState(false)
  // Raised by „Zahlungsdatum eintragen“; the form opens its dates and focuses the field.
  const [zahlungsdatumZeigen, setZahlungsdatumZeigen] = useState(0)
  // The version of the last save, until the reloaded Buchung brings it.
  const [gespeicherteVersion, setGespeicherteVersion] = useState<number | null>(null)

  const abfrage = useQuery({ ...buchungQuery(mandantId, buchungId), retry: false })
  const belege = useQuery(belegeDerBuchungQuery(mandantId, buchungId))
  const ansicht = abfrage.data
  const buchung = ansicht ? zuBuchung(ansicht) : undefined
  const jahrDerBuchung = buchung ? jahrVon(buchung.stichtag) : jahr
  const stammdaten = useEchteStammdaten(mandantId, jahrDerBuchung)
  const meldezeitraeume = useGemeldeteZeitraeume(mandantId, [jahrDerBuchung, jahrVon(heuteEcht())])
  const update = useUpdateBuchung(mandantId)
  const storno = useStornoBuchung(mandantId)
  const zuruecknehmen = useBuchungZuruecknehmen(mandantId)

  // Arriving with #zahlung or #belege (the Buchungen list links there): once the page is there, to that section, with the
  // focus on its heading.
  const sprungziel = useLocation({ select: (location) => location.hash })
  const bereit = ansicht !== undefined && stammdaten.data !== undefined
  const angesprungen = useRef('')
  useEffect(() => {
    if (!bereit || (sprungziel !== 'zahlung' && sprungziel !== 'belege') || angesprungen.current === sprungziel) return
    angesprungen.current = sprungziel
    const ueberschrift = document.getElementById(sprungziel)?.querySelector<HTMLElement>('h2')
    if (!ueberschrift) return
    ueberschrift.focus({ preventScroll: true })
    ueberschrift.scrollIntoView({ block: 'start' })
  }, [bereit, sprungziel])

  if (abfrage.error instanceof ApiError && abfrage.error.status === 404) return <NotFoundPage />

  if (abfrage.isPending || stammdaten.isPending) {
    return (
      <>
        <ZurueckZu />
        <PageHeader title="Buchung" />
        <Loading className="mt-8" />
      </>
    )
  }
  if (!ansicht || !buchung || !stammdaten.data) {
    return (
      <>
        <ZurueckZu />
        <PageHeader title="Buchung" />
        <Notice kind="error" className="mt-8">
          {errorText(abfrage.error ?? stammdaten.error, 'Die Buchung konnte nicht geladen werden. Bitte die Seite neu laden.')}
        </Notice>
      </>
    )
  }

  const { storniertDurch, original } = buchung
  const gemeldet = meldezeitraeume.find((entry) => entry.bezeichnung === buchung.gemeldetIn)
  // A Buchung of a yearly transfer is changed or taken back where it came from; once reported, a Storno corrects it.
  const uebernahme = buchung.jahresuebernahme
  // A Buchung of an invoice follows the invoice: it is corrected there, with a Stornorechnung.
  const rechnung = buchung.rechnung ?? null
  const nurAnsehen = buchung.gesperrt || Boolean(buchung.stornoVonId) || Boolean(storniertDurch) || Boolean(uebernahme) || rechnung !== null
  const stornierbar = !buchung.stornoVonId && !storniertDurch && buchung.status !== 'Vorschlag' && (!uebernahme || buchung.gesperrt) && rechnung === null
  const titel = buchung.stornoVonId ? `Storno ${buchung.belegnummer}` : `${buchung.art} ${buchung.belegnummer}`
  const version = gespeicherteVersion !== null && gespeicherteVersion > buchung.version ? gespeicherteVersion : buchung.version
  const mitBeleg = (belege.data?.length ?? 0) > 0
  // Deleting as the server allows it (BuchungService.DeleteAsync): confirmed and not reported, not from an invoice or a
  // yearly transfer, not cancelled by a Storno, and without a Beleg. Year closed or an Anlage on it: the server says so.
  const loeschbarAusserBeleg = buchung.status === 'Geprueft' && !uebernahme && rechnung === null && !storniertDurch
  const loeschbar = loeschbarAusserBeleg && belege.data !== undefined && belege.data.length === 0
  const ersteBankzeile = ansicht.bankzeilen[0]
  const herkunftSatz =
    ansicht.herkunft === 'Bank' && ersteBankzeile
      ? buchungHerkunft.Bank.satz.replace('Bankzeile', `Bankzeile vom ${formatDate(ersteBankzeile.buchungsdatum)}`)
      : buchungHerkunft[ansicht.herkunft].satz

  const geladen = ansicht
  async function loeschen() {
    await deleteBuchung(mandantId, buchungId, version)
    setLoeschenOffen(false)
    toast({ text: `${loeschTitel(geladen)} gelöscht.` })
    // Away first, so that the page does not ask for the Buchung that is gone; then whatever showed it reloads.
    zurListe(geladen)
    queryClient.removeQueries({ queryKey: buchungenKeys.buchung(mandantId, buchungId) })
    void Promise.all([
      queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) }),
      queryClient.invalidateQueries({ queryKey: belegeKeys.all(mandantId) }),
      queryClient.invalidateQueries({ queryKey: bankKeys.all(mandantId) }),
      queryClient.invalidateQueries({ queryKey: [...stammdatenKey(mandantId, 'vorlagen'), 'fehlend'] }),
    ])
  }

  async function aendern(eingabe: BuchungEingabe) {
    const gespeichert = await update.mutateAsync({ id: buchungId, eingabe: zuApiEingabe(eingabe, { version }) })
    setGespeicherteVersion(gespeichert.version)
    toast({ text: 'Änderungen gespeichert.' })
  }

  async function stornieren(begruendung?: string) {
    const gegenbuchung = await storno.mutateAsync({ id: buchungId, begruendung })
    setStornoOffen(false)
    const stichtag = gegenbuchung.stichtag
    const quartal = `${Math.floor((Number(stichtag.slice(5, 7)) - 1) / 3) + 1}. Quartal ${jahrVon(stichtag)}`
    toast({
      text: `Storniert. Die Gegenbuchung steht im ${quartal}.`,
      undo: () => void zuruecknehmen(gegenbuchung).catch((error: unknown) => toast({ text: errorText(error) })),
    })
    // The button that opened the dialog is gone; the notice that says what happened takes the focus.
    fokusDanach(() => statusHinweis.current?.focus())
  }

  const sperrText =
    buchung.status === 'Festgeschrieben'
      ? 'Mit der Jahreserklärung festgeschrieben. Deshalb lässt sie sich nicht mehr ändern; Korrekturen laufen als Storno.'
      : `In der UVA für das ${buchung.gemeldetIn ?? 'Quartal'} gemeldet${gemeldet?.gemeldetAm ? ` (am ${formatDate(gemeldet.gemeldetAm)})` : ''}. Deshalb lässt sie sich nicht mehr ändern; Korrekturen laufen als Storno. Belege lassen sich weiter zuordnen.`

  return (
    <WidePage wide={mitBeleg}>
      <ZurueckZu />
      <PageHeader
        title={buchung.partnerName || titel}
        lead={
          <>
            <span className="inline-flex flex-wrap items-center gap-x-3 gap-y-1">
              <StatusBadge status={buchung.status} />
              <span>
                {buchung.stornoVonId ? 'Storno' : buchung.art} · {buchung.belegnummer} · {formatDate(buchung.belegdatum)} · <Amount value={bruttoVon(ansicht)} />
              </span>
            </span>
            <span className="mt-1 block text-sm">{herkunftSatz}</span>
          </>
        }
        actions={
          loeschbar || stornierbar ? (
            <>
              {loeschbar ? <Button onClick={() => setLoeschenOffen(true)}>Löschen</Button> : null}
              {stornierbar ? <Button onClick={() => setStornoOffen(true)}>Stornieren</Button> : null}
            </>
          ) : undefined
        }
      />

      <div ref={statusHinweis} tabIndex={-1} className="mt-6 grid gap-2 empty:hidden">
        {buchung.gesperrt ? <Notice>{sperrText}</Notice> : null}
        {uebernahme && !buchung.gesperrt ? (
          <Notice>
            Aus {uebernahme.art === 'Fahrtenliste' ? `der Fahrtenliste ${uebernahme.jahr}` : `der Berechnung „Eigenverbrauch ${uebernahme.jahr}“`} übernommen. Deshalb lässt sie sich
            hier nicht ändern;{' '}
            {uebernahme.art === 'Fahrtenliste' ? (
              <Link to="/m/$mandantId/fahrten" params={{ mandantId }} search={{ jahr: uebernahme.jahr }}>
                auf der Seite „Fahrten“
              </Link>
            ) : (
              <Link to="/m/$mandantId/eigenverbrauch" params={{ mandantId }} search={{ jahr: uebernahme.jahr }}>
                auf der Seite „Eigenverbrauch“
              </Link>
            )}{' '}
            lässt sich die Übernahme zurücknehmen, solange die Buchung nicht gemeldet ist.
          </Notice>
        ) : null}
        {rechnung ? (
          <Notice>
            Gebucht aus der{' '}
            <Link to="/m/$mandantId/rechnungen/$rechnungId" params={{ mandantId, rechnungId: rechnung.id }}>
              {rechnung.stornorechnung ? 'Stornorechnung' : 'Rechnung'} {rechnung.nummer}
            </Link>
            . Sie folgt der Rechnung: Bezahlt wird dort bestätigt, korrigiert mit einer Stornorechnung.
          </Notice>
        ) : null}
        {original ? (
          <Notice>
            Storno zu{' '}
            <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: original.id }}>
              {original.belegnummer} vom {formatDate(original.datum)}
            </Link>
            . Ein Storno hebt deren Beträge mit umgekehrtem Vorzeichen auf und lässt sich nicht ändern.
          </Notice>
        ) : null}
        {storniertDurch ? (
          <Notice>
            Storniert durch das{' '}
            <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: storniertDurch.id }}>
              Storno vom {formatDate(storniertDurch.datum)}
            </Link>
            . Die Buchung bleibt stehen, zählt zusammen mit dem Storno aber nicht mehr.
          </Notice>
        ) : null}
        {/* While the Buchung can be changed, the form says it next to the dates. */}
        {buchung.nachgeholtIn && nurAnsehen ? (
          <Notice>
            Nachgeholt aus dem {buchung.nachgeholtAus} (schon gemeldet): Die Vorsteuer zählt im {buchung.nachgeholtIn}. In der Liste der Buchungen steht
            sie in diesem Zeitraum.
          </Notice>
        ) : null}
        {loeschbarAusserBeleg && mitBeleg ? (
          <p className="text-sm text-ink-muted">Löschen lässt sich die Buchung, sobald kein Beleg mehr an ihr hängt („Beleg lösen“).</p>
        ) : null}
      </div>

      <div className="mt-8">
        <Zahlung
          mandantId={mandantId}
          buchung={ansicht}
          onZahlungsdatumEintragen={nurAnsehen ? undefined : () => setZahlungsdatumZeigen((bisher) => bisher + 1)}
        />
      </div>

      <div className="mt-8">
        <SplitView
          ratio={mitBeleg ? '1:1' : '2:3'}
          first={
            <BelegeDerBuchung
              art="bestehend"
              mandantId={mandantId}
              buchungId={buchungId}
              storno={Boolean(buchung.stornoVonId)}
              vergleich={{ brutto: bruttoVon(ansicht), belegnummer: ansicht.belegnummer }}
            />
          }
          second={
            nurAnsehen ? (
              <BuchungForm readOnly initial={buchung} stammdaten={stammdaten.data} />
            ) : (
              <BuchungForm
                initial={buchung}
                stammdaten={stammdaten.data}
                regelwerkJahr={jahrDerBuchung}
                meldezeitraeume={meldezeitraeume}
                istbesteuerung
                nurWennGeaendert
                dublettenHinweise={{ mandantId, ausserBuchungId: buchungId }}
                submitLabel="Änderungen speichern"
                onSubmit={aendern}
                cancelLabel="Zur Liste"
                onCancel={() => zurListe(buchung)}
                zahlungsdatumZeigen={zahlungsdatumZeigen}
              />
            )
          }
        />
      </div>

      {stornoOffen ? (
        <StornoDialog
          titel={titel}
          zusatz={
            loeschbar
              ? 'Ein Storno lässt die Buchung stehen und hebt sie mit einer Gegenbuchung auf – richtig, wenn der Vorgang nachvollziehbar bleiben soll, etwa bei einer zurückgenommenen Lieferung. Ist die Buchung nur doppelt oder irrtümlich erfasst, passt „Löschen“ besser.'
              : undefined
          }
          onClose={() => setStornoOffen(false)}
          onStorno={stornieren}
        />
      ) : null}
      {loeschenOffen ? <LoeschenDialog mandantId={mandantId} buchung={ansicht} onClose={() => setLoeschenOffen(false)} onLoeschen={loeschen} /> : null}
    </WidePage>
  )
}
