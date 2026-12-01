import { useState } from 'react'
import { errorText } from '../api/queries.ts'
import { summeDerAuswahl, useAbrechnen, type VermittlungsfallView } from '../api/vermittlungsfaelle.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { EmptyState, Notice } from '../ui/Feedback.tsx'
import { SelectField } from '../ui/Field.tsx'
import { formatDate, formatNumber } from '../ui/format.ts'
import { Amount, RowTitle } from '../ui/Layout.tsx'
import { DataTable } from '../ui/Table.tsx'
import { faelleAnzahl } from './texte.ts'

/** The cases waiting for an invoice, by the installer who pays them; the one with most waiting first. */
export function nachAuftraggeber(faelle: readonly VermittlungsfallView[]): { id: string; name: string; faelle: VermittlungsfallView[] }[] {
  const gruppen = new Map<string, { id: string; name: string; faelle: VermittlungsfallView[] }>()
  for (const fall of faelle) {
    if (!fall.auftraggeberId) continue
    const gruppe = gruppen.get(fall.auftraggeberId) ?? {
      id: fall.auftraggeberId,
      name: fall.auftraggeberName ?? 'Auftraggeber',
      faelle: [],
    }
    gruppe.faelle.push(fall)
    gruppen.set(fall.auftraggeberId, gruppe)
  }
  return [...gruppen.values()].sort((a, b) => b.faelle.length - a.faelle.length || a.name.localeCompare(b.name, 'de-AT'))
}

/**
 * „Abrechnen“: the orders of one installer that came through and wait, ticked, turn into one invoice draft with a line
 * per case. Nothing is issued or booked here; the draft opens next, to be checked and issued. The same choice can instead
 * be settled with the installer's credit note.
 */
export function AbrechnenDialog({
  mandantId,
  wartend,
  onDraft,
  onGutschrift,
  onClose,
}: {
  mandantId: string
  /** Cases with an order and a commission that no invoice or draft has yet. */
  wartend: readonly VermittlungsfallView[]
  /** The draft as the server created it, with its total; the page opens it. */
  onDraft: (entwurf: { id: string; summe: number | null }, faelle: VermittlungsfallView[]) => void
  onGutschrift: (faelle: VermittlungsfallView[]) => void
  onClose: () => void
}) {
  const gruppen = nachAuftraggeber(wartend)
  const [auftraggeberId, setAuftraggeberId] = useState(gruppen[0]?.id ?? '')
  const gruppe = gruppen.find((entry) => entry.id === auftraggeberId) ?? gruppen[0]
  const [ausgewaehlt, setAusgewaehlt] = useState<Set<string>>(() => new Set(gruppe?.faelle.map((fall) => fall.id)))
  const abrechnen = useAbrechnen(mandantId)
  const [fehler, setFehler] = useState<string | null>(null)

  const faelle = gruppe?.faelle.filter((fall) => ausgewaehlt.has(fall.id)) ?? []

  function anlegen() {
    if (!gruppe || faelle.length === 0) {
      setFehler('Bitte mindestens einen Fall ankreuzen.')
      return
    }
    setFehler(null)
    // The service period of a commission: the days the orders were placed.
    const tage = faelle
      .map((fall) => fall.auftragsdatum)
      .filter((tag): tag is string => tag !== null)
      .sort()
    abrechnen.mutate(
      {
        geschaeftspartnerId: gruppe.id,
        leistungVon: tage[0] ?? null,
        leistungBis: tage.at(-1) ?? null,
        betreff: 'Vermittlungsprovision',
        fallIds: faelle.map((fall) => fall.id),
      },
      {
        onSuccess: (entwurf) => onDraft({ id: entwurf.id, summe: entwurf.summeBrutto ?? entwurf.summeNetto }, faelle),
        onError: (error) => setFehler(errorText(error, 'Der Rechnungsentwurf konnte nicht angelegt werden.')),
      },
    )
  }

  if (!gruppe) {
    // Reached by address after the last order was invoiced: nothing waits any more.
    return (
      <Dialog title="Abrechnen" description="Ausgewählte Aufträge werden ein Rechnungsentwurf an ihren Auftraggeber." onClose={onClose}>
        <EmptyState title="Kein Auftrag wartet auf die Rechnung">
          Jeder Fall mit erteiltem Auftrag steht schon auf einer Rechnung, in einem Entwurf oder ist mit einer Gutschrift abgerechnet.
        </EmptyState>
        <DialogActions>
          <Button onClick={onClose}>Schließen</Button>
        </DialogActions>
      </Dialog>
    )
  }

  return (
    <Dialog
      title="Abrechnen"
      description="Die angekreuzten Fälle kommen auf eine Rechnung an ihren Auftraggeber, je Fall eine Zeile mit Auftragsnummer, Auftragssumme und Provision."
      size="xl"
      onClose={onClose}
    >
      {gruppen.length > 1 ? (
        <SelectField
          label="Auftraggeber"
          hint="Eine Rechnung geht immer an einen Auftraggeber."
          value={gruppe?.id ?? ''}
          onChange={(event) => {
            const neu = gruppen.find((entry) => entry.id === event.target.value)
            setAuftraggeberId(event.target.value)
            setAusgewaehlt(new Set(neu?.faelle.map((fall) => fall.id)))
          }}
          className="sm:max-w-md"
        >
          {gruppen.map((entry) => (
            <option key={entry.id} value={entry.id}>
              {entry.name} ({faelleAnzahl(entry.faelle.length)})
            </option>
          ))}
        </SelectField>
      ) : (
        <p>
          An <strong>{gruppe?.name}</strong>
        </p>
      )}

      <div className="mt-4">
        <DataTable
          caption={`Aufträge von ${gruppe?.name ?? ''}, die auf die Rechnung warten`}
          rows={gruppe?.faelle ?? []}
          rowKey={(fall) => fall.id}
          selection={{
            selected: ausgewaehlt,
            onSelectedChange: setAusgewaehlt,
            rowLabel: (fall) => fall.bezeichnung,
          }}
          columns={[
            {
              key: 'fall',
              header: 'Projekt',
              cell: (fall) => (
                <RowTitle
                  title={fall.bezeichnung}
                  sub={[fall.auftragsnummer, fall.auftragsdatum ? `vom ${formatDate(fall.auftragsdatum)}` : null, fall.endkunde].filter(Boolean).join(' · ')}
                />
              ),
              footer: `${faelleAnzahl(faelle.length)} ausgewählt, zusammen`,
            },
            {
              key: 'auftrag',
              header: 'Auftrag',
              align: 'right',
              hideOnPhone: true,
              cell: (fall) => (
                <span className="grid">
                  {fall.auftragssumme !== null ? <Amount value={fall.auftragssumme} /> : '–'}
                  {fall.provisionssatzProzent !== null ? <span className="text-sm text-ink-muted">{formatNumber(fall.provisionssatzProzent)} %</span> : null}
                </span>
              ),
            },
            {
              key: 'provision',
              header: 'Provision',
              align: 'right',
              cell: (fall) => <Amount value={fall.provision ?? 0} />,
              footer: <Amount value={summeDerAuswahl(faelle)} />,
            },
          ]}
        />
      </div>

      <p className="mt-4 text-sm text-ink-muted">
        Danach öffnet sich der Rechnungsentwurf: prüfen und ausstellen. Bis dahin ist nichts gebucht, und der Entwurf lässt sich noch ändern oder löschen.
      </p>
      {fehler ? (
        <Notice kind="error" className="mt-4">
          {fehler}
        </Notice>
      ) : null}

      <DialogActions className="items-center sm:justify-between">
        <TextButton
          className="max-sm:order-last max-sm:w-full max-sm:py-2 max-sm:text-center"
          disabled={faelle.length === 0 || abrechnen.isPending}
          onClick={() => onGutschrift(faelle)}
        >
          Stattdessen mit Gutschrift des Auftraggebers …
        </TextButton>
        <div className="flex flex-wrap justify-end gap-2 max-sm:w-full max-sm:[&>button]:flex-1">
          <Button onClick={onClose} disabled={abrechnen.isPending}>
            Abbrechen
          </Button>
          <Button variant="primary" onClick={anlegen} disabled={abrechnen.isPending || faelle.length === 0}>
            {abrechnen.isPending ? 'Wird angelegt …' : 'Rechnungsentwurf anlegen'}
          </Button>
        </div>
      </DialogActions>
    </Dialog>
  )
}
