import { useMutation, useQueryClient } from '@tanstack/react-query'
import type { ReactNode } from 'react'
import type { PartnerVorschlag } from '../../api/belegerkennung.ts'
import { errorText } from '../../api/queries.ts'
import { createRecord, stammdatenKey, type RecordData, type StoredRecord } from '../../api/stammdaten.ts'
import { RecordForm } from '../../stammdaten/RecordForm.tsx'
import { geschaeftspartner, type FieldDef } from '../../stammdaten/resources.ts'
import { Button, TextButton } from '../../ui/Button.tsx'
import { Dialog } from '../../ui/Dialog.tsx'
import { Notice } from '../../ui/Feedback.tsx'
import type { BuchungArt, Partner, PrototypStammdaten } from '../model.ts'
import { findePartner, kategorieVon, schluesselVon, type PositionWerte } from './werte.ts'

// A Geschäftspartner that does not exist yet, created right at the field: with everything read off the Beleg in one click,
// or from the typed name in a short form. Created is only what a person confirms; IBANs only serve to match bank lines.

/** The fields a Buchung needs of a new partner; the rest is added in the Stammdaten when it is wanted. */
const kurzeFelder = ['name', 'uid', 'country', 'street', 'postalCode', 'city', 'defaultKategorieId', 'defaultSteuerschluessel', 'ibans']

const land = new Intl.DisplayNames(['de-AT'], { type: 'region' })

const klein = (text: string) => text.trim().toLocaleLowerCase('de-AT')

/** What the server expects for a new partner; the field `start` leaves out are empty. */
function daten(start: RecordData, art: BuchungArt): RecordData {
  return {
    uid: null,
    street: null,
    postalCode: null,
    city: null,
    country: null,
    email: null,
    ibans: [],
    senderAddresses: [],
    defaultKategorieId: null,
    defaultSteuerschluessel: null,
    addressAddition: null,
    note: null,
    ...start,
    isCustomer: art === 'Einnahme',
    isSupplier: art === 'Ausgabe',
  }
}

/** Creates the partner and puts it into the list at once, so that the form finds it by its name. */
function useAnlegen(mandantId: string) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (data: RecordData) => createRecord(mandantId, 'geschaeftspartner', data),
    onSuccess: (angelegt) => {
      const key = stammdatenKey(mandantId, 'geschaeftspartner')
      client.setQueryData<StoredRecord[]>(key, (alt) => (alt ? [...alt, angelegt] : alt))
      void client.invalidateQueries({ queryKey: key })
    },
  })
}

/** The usual Kategorie and Steuerschlüssel of a new partner: those of the one position, once its Kategorie is chosen. */
function ueblich(positionen: readonly PositionWerte[], stammdaten: PrototypStammdaten, art: BuchungArt): RecordData {
  const [erste, ...weitere] = positionen
  if (!erste || weitere.length > 0 || kategorieVon(stammdaten.kategorien, erste.kategorieId)?.art !== art) return {}
  return { defaultKategorieId: erste.kategorieId, defaultSteuerschluessel: erste.steuerschluessel || null }
}

/**
 * Below the partner field while it names no known partner: what was read off the Beleg, to be created in one click, or the
 * way to create the typed name. Nothing while the typed text still fits a known partner.
 */
export function NeuerPartner({
  mandantId,
  art,
  text,
  vorschlag,
  onNachlesen,
  stammdaten,
  positionen,
  abgelehnt,
  onGewaehlt,
  onBearbeiten,
}: {
  mandantId: string
  art: BuchungArt
  /** What stands in the partner field. */
  text: string
  vorschlag: PartnerVorschlag | null | undefined
  /** Given when the address was not kept with this older result: reads the Beleg again. */
  onNachlesen: (() => void) | undefined
  stammdaten: PrototypStammdaten
  positionen: readonly PositionWerte[]
  /** The field shows an error: then the way to a new partner stands there even while the text fits a known one. */
  abgelehnt: boolean
  onGewaehlt: (name: string, neu: boolean) => void
  onBearbeiten: (start: RecordData) => void
}) {
  const anlegen = useAnlegen(mandantId)
  const partner = stammdaten.partner
  const getippt = klein(text)
  if (findePartner(partner, text)) return null

  if (vorschlag && (getippt === '' || klein(vorschlag.name).includes(getippt) || getippt.includes(klein(vorschlag.name)))) {
    // Created meanwhile, for example with another Beleg of the same firm: only to be taken.
    const bekannt = partner.find((entry) => (vorschlag.uid !== null && entry.uid === vorschlag.uid) || klein(entry.name) === klein(vorschlag.name))
    if (bekannt) {
      return (
        <Kasten titel={`Auf dem Beleg steht „${bekannt.name}“.`}>
          <Button size="sm" onClick={() => onGewaehlt(bekannt.name, false)}>
            Übernehmen
          </Button>
        </Kasten>
      )
    }

    const start: RecordData = { ...vorschlag, ...ueblich(positionen, stammdaten, art) }
    const kategorie = kategorieVon(stammdaten.kategorien, String(start['defaultKategorieId'] ?? ''))
    const schluessel = kategorie ? schluesselVon(stammdaten.steuerschluessel, start['defaultSteuerschluessel'] as Partner['standardSteuerschluessel'])?.label : undefined
    const zeilen = [
      [vorschlag.street || vorschlag.city ? 'Anschrift' : 'Land', [vorschlag.street, [vorschlag.postalCode, vorschlag.city].filter(Boolean).join(' '), vorschlag.country ? land.of(vorschlag.country) : null].filter(Boolean).join(', ')],
      ['UID', vorschlag.uid ?? ''],
      ['IBAN', vorschlag.ibans.join(', ')],
      ['Üblich', [kategorie?.name, schluessel].filter(Boolean).join(' · ')],
    ].filter(([, wert]) => wert)
    return (
      <Kasten titel={`Neu laut Beleg: ${vorschlag.name}`}>
        {zeilen.length > 0 ? (
          <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-[0.9375rem]">
            {zeilen.map(([name, wert]) => (
              <div key={name} className="contents">
                <dt className="text-ink-muted">{name}</dt>
                <dd className="min-w-0 [overflow-wrap:anywhere]">{wert}</dd>
              </div>
            ))}
          </dl>
        ) : null}
        {onNachlesen ? (
          <p className="text-[0.9375rem]">
            Bei diesem Beleg wurde die Anschrift noch nicht gespeichert. Noch einmal lesen holt sie; das kostet wieder und füllt das Formular neu.
          </p>
        ) : vorschlag.country === null ? <p className="text-[0.9375rem]">Das Land steht nicht auf dem Beleg; bitte beim Anlegen angeben.</p> : null}
        <div className="flex flex-wrap items-center gap-x-5 gap-y-2">
          {onNachlesen ? (
            <Button size="sm" disabled={anlegen.isPending} onClick={onNachlesen}>
              Noch einmal lesen
            </Button>
          ) : null}
          <Button
            size="sm"
            variant={onNachlesen ? 'ghost' : 'secondary'}
            disabled={anlegen.isPending}
            onClick={() =>
              // Without the country a person has to look first: it decides how Umsatzsteuer is treated.
              vorschlag.country === null
                ? onBearbeiten({ ...start, country: vorschlag.postalCode?.length === 4 ? 'AT' : null })
                : anlegen.mutate(daten(start, art), { onSuccess: (angelegt) => onGewaehlt(geschaeftspartner.label(angelegt.data), true) })
            }
          >
            {anlegen.isPending ? 'Wird angelegt …' : vorschlag.country === null ? 'Ergänzen und anlegen' : onNachlesen ? 'Ohne Anschrift anlegen' : 'Partner anlegen'}
          </Button>
          {vorschlag.country === null ? null : (
            <TextButton disabled={anlegen.isPending} onClick={() => onBearbeiten(start)}>
              Vorher ändern
            </TextButton>
          )}
        </div>
        {anlegen.error ? <Notice kind="error">{errorText(anlegen.error, 'Der Partner ließ sich nicht anlegen. Bitte „Vorher ändern“ wählen und die Angaben prüfen.')}</Notice> : null}
      </Kasten>
    )
  }

  if (getippt === '' || (!abgelehnt && partner.some((entry) => klein(entry.name).includes(getippt)))) return null
  return (
    <Kasten titel={`„${text.trim()}“ gibt es noch nicht.`}>
      <Button size="sm" onClick={() => onBearbeiten({ name: text.trim(), country: vorschlag ? vorschlag.country : 'AT', ...ueblich(positionen, stammdaten, art) })}>
        Neu anlegen
      </Button>
    </Kasten>
  )
}

function Kasten({ titel, children }: { titel: string; children: ReactNode }) {
  return (
    <div role="group" aria-label="Neuer Geschäftspartner" className="grid justify-items-start gap-3 rounded-control bg-sunken px-3.5 py-3">
      <p className="font-medium [overflow-wrap:anywhere]">{titel}</p>
      {children}
    </div>
  )
}

/** The short form of a new partner, filled in as far as it is known. To be placed outside the form of the Buchung. */
export function NeuerPartnerDialog({
  mandantId,
  art,
  start,
  onClose,
  onAngelegt,
}: {
  mandantId: string
  art: BuchungArt
  start: RecordData
  onClose: () => void
  onAngelegt: (partner: Pick<Partner, 'name' | 'standardKategorieId' | 'standardSteuerschluessel'>) => void
}) {
  const anlegen = useAnlegen(mandantId)
  const felder = kurzeFelder.flatMap((name): FieldDef[] => {
    const feld = geschaeftspartner.fields.find((entry) => entry.name === name)
    if (!feld) return []
    if (name === 'country') return [{ ...feld, required: true }]
    if (name === 'defaultSteuerschluessel') return [{ ...feld, seite: () => art }]
    return [feld]
  })
  return (
    <Dialog
      wide
      title="Neuer Geschäftspartner"
      description={`Wird als ${art === 'Ausgabe' ? 'Lieferant' : 'Kunde'} angelegt. Nötig sind nur Name und Land; alles Weitere lässt sich später in den Stammdaten ergänzen.`}
      onClose={onClose}
    >
      <RecordForm
        mandantId={mandantId}
        fields={felder}
        data={null}
        start={start}
        submitLabel="Anlegen"
        onCancel={onClose}
        onSubmit={async (eingabe) => {
          const { data } = await anlegen.mutateAsync(daten(eingabe, art))
          onAngelegt({
            name: geschaeftspartner.label(data),
            standardKategorieId: (data['defaultKategorieId'] as string | null) ?? undefined,
            standardSteuerschluessel: (data['defaultSteuerschluessel'] as Partner['standardSteuerschluessel'] | null) ?? undefined,
          })
        }}
      />
    </Dialog>
  )
}
