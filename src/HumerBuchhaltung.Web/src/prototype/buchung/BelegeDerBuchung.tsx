import { useQueries, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useId, useRef, useState } from 'react'
import {
  belegeDerBuchungQuery,
  belegeQuery,
  belegQuery,
  useDiscardBeleg,
  useLinkBeleg,
  useRestoreBeleg,
  useUnlinkBeleg,
  type Beleg,
  type BelegUploadResult,
} from '../../api/belege.ts'
import { buchungenKeys } from '../../api/buchungen.ts'
import { errorText } from '../../api/queries.ts'
import { BelegAnzeige } from '../../belege/BelegAnzeige.tsx'
import { BelegHochladen } from '../../belege/BelegHochladen.tsx'
import { belegHerkunft, belegName } from '../../belege/belegTexte.ts'
import { Button } from '../../ui/Button.tsx'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import { SelectField } from '../../ui/Field.tsx'
import { formatDate } from '../../ui/format.ts'
import { useToast } from '../../ui/Toast.tsx'

type Props =
  | {
      /** A stored Buchung: every step (add, take off, discard) happens at once, with „Rückgängig“. */
      art: 'bestehend'
      mandantId: string
      buchungId: string
      /** A Storno has no Belege of its own. */
      storno?: boolean
    }
  | {
      /**
       * A Buchung being entered: uploaded or chosen Belege wait in the Belegprüfung and are laid to the
       * Buchung when it is saved (`belegIds` of the create). The page keeps the list.
       */
      art: 'neu'
      mandantId: string
      belegIds: readonly string[]
      onBelegIdsChange: (belegIds: string[]) => void
    }

/**
 * The documents beside the Buchung form: the stored Belege (several are possible: invoice, delivery
 * note, a second photo), adding files by choosing or dropping them, laying one that waits in the
 * Belegprüfung to the Buchung, taking one off and discarding one – the last two with „Rückgängig“.
 * On a phone the documents stay folded until wanted, so that the fields come first.
 */
export function BelegeDerBuchung(props: Props) {
  const { mandantId } = props
  const queryClient = useQueryClient()
  const toast = useToast()
  const link = useLinkBeleg(mandantId)
  const unlink = useUnlinkBeleg(mandantId)
  const discard = useDiscardBeleg(mandantId)
  const restore = useRestoreBeleg(mandantId)
  const [offen, setOffen] = useState(false)
  const id = useId()
  // A Beleg taken off takes its buttons along; the focus goes to the heading of the Belege instead of the page.
  const ueberschrift = useRef<HTMLHeadingElement>(null)
  const fokusZurUeberschrift = () => ueberschrift.current?.focus()

  const neu = props.art === 'neu'
  const gespeichert = useQuery({ ...belegeDerBuchungQuery(mandantId, props.art === 'bestehend' ? props.buchungId : ''), enabled: !neu })
  const gewaehlt = useQueries({
    queries: (neu ? props.belegIds : []).map((belegId) => ({ ...belegQuery(mandantId, belegId), retry: false })),
  })
  const belege: Beleg[] = neu ? gewaehlt.flatMap((result) => result.data ?? []) : (gespeichert.data ?? [])
  const laedt = neu ? gewaehlt.some((result) => result.isPending) : gespeichert.isPending
  const beschaeftigt = link.isPending || unlink.isPending || discard.isPending || restore.isPending

  /** The Buchungsliste shows which Buchung has a Beleg; after a change it reloads. */
  const buchungenNeuLaden = () => void queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) })

  async function versuche<T>(schritt: () => Promise<T>): Promise<T | undefined> {
    try {
      return await schritt()
    } catch (error) {
      toast({ text: errorText(error, 'Das hat nicht geklappt. Bitte noch einmal versuchen.') })
      return undefined
    } finally {
      buchungenNeuLaden()
    }
  }

  // --- A Buchung being entered: the page keeps the list --------------------------------------------

  function aufnehmen(belegId: string) {
    if (props.art !== 'neu' || props.belegIds.includes(belegId)) return
    props.onBelegIdsChange([...props.belegIds, belegId])
  }

  function herausnehmen(beleg: Beleg) {
    if (props.art !== 'neu') return
    const vorher = props.belegIds
    props.onBelegIdsChange(vorher.filter((entry) => entry !== beleg.id))
    fokusZurUeberschrift()
    toast({ text: `„${belegName(beleg)}“ herausgenommen. Er wartet in der Belegprüfung.`, undo: () => props.onBelegIdsChange([...vorher]) })
  }

  // --- Either way -----------------------------------------------------------------------------------

  async function loesen(beleg: Beleg) {
    if (props.art !== 'bestehend') return herausnehmen(beleg)
    const buchungId = props.buchungId
    if ((await versuche(() => unlink.mutateAsync(beleg.id))) === undefined) return
    fokusZurUeberschrift()
    toast({
      text: `„${belegName(beleg)}“ von der Buchung gelöst. Er wartet wieder in der Belegprüfung.`,
      undo: () => void versuche(() => link.mutateAsync({ belegId: beleg.id, buchungId })),
    })
  }

  /** Discards the Beleg (a stored Buchung lets it go first); „Rückgängig“ brings it back where it was. */
  async function verwerfen(beleg: Beleg) {
    if (props.art === 'bestehend') {
      const buchungId = props.buchungId
      const geloest = await versuche(() => unlink.mutateAsync(beleg.id))
      if (geloest === undefined) return
      if ((await versuche(() => discard.mutateAsync(beleg.id))) === undefined) {
        await versuche(() => link.mutateAsync({ belegId: beleg.id, buchungId }))
        return
      }
      fokusZurUeberschrift()
      toast({
        text: `„${belegName(beleg)}“ verworfen. Er wird nicht gebucht.`,
        undo: () => void versuche(async () => link.mutateAsync({ belegId: (await restore.mutateAsync(beleg.id)).id, buchungId })),
      })
      return
    }
    const vorher = props.belegIds
    if ((await versuche(() => discard.mutateAsync(beleg.id))) === undefined) return
    props.onBelegIdsChange(vorher.filter((entry) => entry !== beleg.id))
    fokusZurUeberschrift()
    toast({
      text: `„${belegName(beleg)}“ verworfen. Er wird nicht gebucht.`,
      undo: () =>
        void versuche(async () => {
          await restore.mutateAsync(beleg.id)
          props.onBelegIdsChange([...vorher])
        }),
    })
  }

  async function zuordnen(belegId: string) {
    if (props.art === 'neu') {
      aufnehmen(belegId)
      return
    }
    const buchungId = props.buchungId
    const beleg = await link.mutateAsync({ belegId, buchungId }).finally(buchungenNeuLaden)
    toast({ text: `„${belegName(beleg)}“ zugeordnet.`, undo: () => void versuche(() => unlink.mutateAsync(belegId)) })
  }

  function hochgeladen(ergebnis: BelegUploadResult) {
    // A file that waits (new, or sent before and not yet booked) belongs to this Buchung; the
    // upload's own sentence says where any other one stands.
    if (neu && ergebnis.beleg.zustand === 'Offen') aufnehmen(ergebnis.beleg.id)
    if (!neu) buchungenNeuLaden()
  }

  if (props.art === 'bestehend' && props.storno) {
    return (
      <div className="grid gap-3">
        <h2 className="text-xl">Belege</h2>
        <p className="text-ink-muted">Ein Storno hat keinen eigenen Beleg; er gehört zur ursprünglichen Buchung.</p>
      </div>
    )
  }

  return (
    <div className="grid gap-5">
      <div className="grid gap-3">
        <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
          <h2 ref={ueberschrift} tabIndex={-1} className="text-xl">
            {belege.length > 1 ? `${belege.length} Belege` : 'Beleg'}
          </h2>
          <Button size="sm" className="lg:hidden" aria-expanded={offen} aria-controls={id} onClick={() => setOffen((jetzt) => !jetzt)}>
            {offen ? 'Ausblenden' : belege.length > 1 ? 'Belege anzeigen' : belege.length === 1 ? 'Beleg anzeigen' : 'Beleg hinzufügen'}
          </Button>
        </div>

        {laedt ? (
          <Loading>Belege werden geladen …</Loading>
        ) : !neu && gespeichert.isError ? (
          <Notice kind="error">{errorText(gespeichert.error, 'Die Belege lassen sich gerade nicht laden. Bitte die Seite neu laden.')}</Notice>
        ) : belege.length === 0 ? (
          <p className="text-ink-muted">{neu ? 'Noch kein Beleg. Hier hochladen oder einen aus der Belegprüfung zuordnen.' : 'Zu dieser Buchung gibt es noch keinen Beleg.'}</p>
        ) : null}
      </div>

      {/* On a phone the fields come first: documents, upload and picker stay folded until wanted. */}
      <div id={id} className={offen ? 'grid gap-5' : 'grid gap-5 max-lg:hidden'}>
        {belege.length > 0 ? (
          <ul className="grid gap-6">
            {belege.map((beleg) => (
              <li key={beleg.id} className="grid gap-1">
                <p className="text-sm text-ink-muted">{belegHerkunft(beleg)}</p>
                <BelegAnzeige
                  mandantId={mandantId}
                  beleg={beleg}
                  hoehe={belege.length > 1 ? 'h-[min(60dvh,44rem)]' : undefined}
                  aktionen={
                    beleg.aufbewahrenBis ? (
                      // The Beleg of a festgeschriebene Buchung stays with it (closed year).
                      <span className="text-sm text-ink-muted">Aufzubewahren mindestens bis {formatDate(beleg.aufbewahrenBis)}</span>
                    ) : (
                      <>
                        <Button
                          size="sm"
                          variant="ghost"
                          disabled={beschaeftigt}
                          aria-label={neu ? `„${belegName(beleg)}“ herausnehmen` : `„${belegName(beleg)}“ von der Buchung lösen`}
                          onClick={() => void loesen(beleg)}
                        >
                          {neu ? 'Herausnehmen' : 'Lösen'}
                        </Button>
                        <Button size="sm" variant="ghost" disabled={beschaeftigt} aria-label={`„${belegName(beleg)}“ verwerfen`} onClick={() => void verwerfen(beleg)}>
                          Verwerfen
                        </Button>
                      </>
                    )
                  }
                />
              </li>
            ))}
          </ul>
        ) : null}

        <BelegHochladen
        mandantId={mandantId}
        buchungId={props.art === 'bestehend' ? props.buchungId : undefined}
        label={belege.length > 0 ? 'Weiteren Beleg hinzufügen' : 'Beleg hinzufügen'}
        hint={
          neu
            ? 'PDF, JPEG, PNG oder WebP, bis 25 MB. Gespeichert wird die Datei gleich; zur Buchung gehört sie mit dem Speichern. Wird die Buchung nicht gespeichert, wartet sie in der Belegprüfung.'
            : 'PDF, JPEG, PNG oder WebP, bis 25 MB. Die Datei gehört gleich zu dieser Buchung.'
        }
        scanZweck="buchung"
        onHochgeladen={hochgeladen}
        />

        <AusDerBelegpruefung mandantId={mandantId} ausser={belege.map((beleg) => beleg.id)} onZuordnen={zuordnen} />
      </div>
    </div>
  )
}

/** Picks a Beleg that waits in the Belegprüfung, for a Buchung whose document is there already. */
function AusDerBelegpruefung({ mandantId, ausser, onZuordnen }: { mandantId: string; ausser: readonly string[]; onZuordnen: (belegId: string) => Promise<void> }) {
  const wartend = useQuery(belegeQuery(mandantId, 'Offen'))
  const [gewaehlt, setGewaehlt] = useState('')
  const [fehler, setFehler] = useState<string | null>(null)
  const [laeuft, setLaeuft] = useState(false)
  const waehlbar = (wartend.data ?? []).filter((beleg) => !ausser.includes(beleg.id))

  if (wartend.isPending) return null
  if (waehlbar.length === 0) {
    return (
      <p className="text-sm text-ink-muted">
        In der <Link to="/m/$mandantId/belege" params={{ mandantId }}>Belegprüfung</Link> wartet gerade kein weiterer Beleg.
      </p>
    )
  }

  return (
    <form
      noValidate
      className="grid gap-3"
      onSubmit={(event) => {
        event.preventDefault()
        if (!gewaehlt) {
          setFehler('Bitte zuerst einen Beleg wählen.')
          return
        }
        setLaeuft(true)
        setFehler(null)
        onZuordnen(gewaehlt)
          .then(() => setGewaehlt(''))
          .catch((error: unknown) => setFehler(errorText(error, 'Das hat nicht geklappt. Bitte noch einmal versuchen.')))
          .finally(() => setLaeuft(false))
      }}
    >
      <SelectField
        label="Aus der Belegprüfung zuordnen"
        hint={waehlbar.length === 1 ? 'Ein Beleg wartet dort.' : `${waehlbar.length} Belege warten dort, der älteste zuerst.`}
        value={gewaehlt}
        error={fehler ?? undefined}
        onChange={(event) => {
          setGewaehlt(event.target.value)
          setFehler(null)
        }}
      >
        <option value="">Bitte wählen</option>
        {waehlbar.map((beleg) => (
          <option key={beleg.id} value={beleg.id}>
            {belegName(beleg)} · {belegHerkunft(beleg)}
          </option>
        ))}
      </SelectField>
      <div>
        <Button type="submit" disabled={laeuft}>
          {laeuft ? 'Wird zugeordnet …' : 'Zuordnen'}
        </Button>
      </div>
    </form>
  )
}
