import { ChevronDown, X } from 'lucide-react'
import { useId, useState, type Ref } from 'react'
import { Button } from '../../../ui/Button.tsx'
import { cx } from '../../../ui/cx.ts'
import { CheckField, SelectField, TextField } from '../../../ui/Field.tsx'
import { Toolbar } from '../../../ui/Layout.tsx'
import { Segmented } from '../../../ui/Segmented.tsx'
import type { BuchungArt, BuchungStatus, Kategorie, Meldezeitraum, Partner } from '../../model.ts'
import type { BuchungenSuche } from '../../search.ts'
import { statusText } from '../../components/StatusBadge.tsx'

export const wholeYear = 'jahr'

export interface FilterCounts {
  /** Rows per quarter ID and for `wholeYear`, with every other filter applied. */
  zeitraum: Record<string, number>
  art: Record<BuchungArt | 'alle', number>
}

/** What the less used filters can choose from: only what occurs in the year. */
export interface FilterOptions {
  zeitraeume: readonly Meldezeitraum[]
  status: readonly BuchungStatus[]
  partner: readonly Partner[]
  kategorien: readonly Kategorie[]
}

/** Said in the option itself, so that nobody has to guess what a state means. The list shows no mark for Geprüft. */
const statusHints: Record<BuchungStatus, string> = {
  Vorschlag: 'noch nicht bestätigt',
  Geprueft: 'bestätigt, noch änderbar',
  Gemeldet: 'in abgegebener UVA',
  Festgeschrieben: 'in abgegebener Erklärung',
}

/**
 * The filters of the Buchungsliste. Period, Art and search are always in view; Status, Partner,
 * Kategorie, „ohne Beleg“, „unbezahlt“ and „ohne Bankzeile“ open on demand and show as removable
 * chips while set, so that the active filters are always recognisable even with the panel closed.
 * The pair of a possible duplicate is chosen at the row and shows only as a chip.
 */
export function BuchungenFilter({
  filter,
  zeitraumId,
  counts,
  options,
  partnerName,
  kategorieName,
  doppeltName,
  searchRef,
  onChange,
}: {
  filter: BuchungenSuche
  /** The chosen quarter, or `wholeYear`. */
  zeitraumId: string
  counts: FilterCounts
  options: FilterOptions
  partnerName: string | undefined
  kategorieName: string | undefined
  /** The Buchung whose possible duplicates are shown: „RE-2026-0231 vom 24.09.2026“. */
  doppeltName: string | undefined
  searchRef: Ref<HTMLInputElement>
  onChange: (patch: Partial<BuchungenSuche>) => void
}) {
  const panelId = useId()
  const [panelOpen, setPanelOpen] = useState(false)

  // The search field shows what is typed; the address follows at once (replacing, not adding
  // to the history). When the address changes by itself (back, a link), the field follows it.
  const [draft, setDraft] = useState(filter.suche ?? '')
  const [seen, setSeen] = useState(filter.suche)
  if (filter.suche !== seen) {
    setSeen(filter.suche)
    if ((filter.suche ?? '') !== draft && !(filter.suche === undefined && draft.trim() === '')) setDraft(filter.suche ?? '')
  }

  const chips: { key: keyof BuchungenSuche; label: string }[] = []
  if (filter.status) chips.push({ key: 'status', label: `Status: ${statusText(filter.status)}` })
  if (filter.partner) chips.push({ key: 'partner', label: `Partner: ${partnerName ?? 'unbekannt'}` })
  if (filter.kategorie) chips.push({ key: 'kategorie', label: `Kategorie: ${kategorieName ?? 'unbekannt'}` })
  if (filter.ohneBeleg) chips.push({ key: 'ohneBeleg', label: 'Nur ohne Beleg' })
  if (filter.unbezahlt) chips.push({ key: 'unbezahlt', label: 'Nur unbezahlte' })
  if (filter.ohneBankzeile) chips.push({ key: 'ohneBankzeile', label: 'Nur ohne Bankzeile' })
  if (filter.doppelt) chips.push({ key: 'doppelt', label: `Möglicherweise doppelt: ${doppeltName ?? 'unbekannte Buchung'}` })

  const art = filter.art ?? 'alle'
  const einnahmeKategorien = options.kategorien.filter((kategorie) => kategorie.art === 'Einnahme')
  const ausgabeKategorien = options.kategorien.filter((kategorie) => kategorie.art === 'Ausgabe')

  return (
    <div className="grid gap-3">
      <Toolbar
        label="Filter"
        end={
          <Button aria-expanded={panelOpen} aria-controls={panelId} onClick={() => setPanelOpen((open) => !open)}>
            Weitere Filter
            {chips.length > 0 ? (
              <span className="rounded-full bg-accent-soft px-2 text-sm font-semibold text-accent tabular-nums">
                {chips.length}
                <span className="sr-only"> aktiv</span>
              </span>
            ) : null}
            <ChevronDown aria-hidden="true" className={cx('size-4 transition-transform motion-reduce:transition-none', panelOpen && 'rotate-180')} />
          </Button>
        }
      >
        <Segmented
          label="Zeitraum"
          value={zeitraumId}
          onValueChange={(value) => onChange({ zeitraum: value === wholeYear ? undefined : value })}
          options={[
            { value: wholeYear, label: 'Ganzes Jahr', count: counts.zeitraum[wholeYear] },
            ...options.zeitraeume.map((zeitraum) => ({
              value: zeitraum.id,
              label: (
                <>
                  <span aria-hidden="true">Q{zeitraum.quartal}</span>
                  <span className="sr-only">{zeitraum.bezeichnung}</span>
                </>
              ),
              count: counts.zeitraum[zeitraum.id],
            })),
          ]}
        />
        <Segmented
          label="Art"
          value={art}
          onValueChange={(value) => onChange({ art: value === 'alle' ? undefined : value })}
          options={[
            { value: 'alle', label: 'Alle', count: counts.art.alle },
            { value: 'Einnahme', label: 'Einnahmen', count: counts.art.Einnahme },
            { value: 'Ausgabe', label: 'Ausgaben', count: counts.art.Ausgabe },
          ]}
        />
        <div className="min-w-0 flex-1 sm:min-w-72">
          <TextField
            ref={searchRef}
            label="Suche"
            type="search"
            value={draft}
            placeholder="Text, Partner, Beleg-Nr. oder Betrag"
            onChange={(event) => {
              setDraft(event.target.value)
              onChange({ suche: event.target.value.trim() === '' ? undefined : event.target.value })
            }}
          />
        </div>
      </Toolbar>

      {panelOpen ? (
        <div id={panelId} className="grid items-end gap-4 rounded-card border border-line bg-surface p-4 sm:grid-cols-2 lg:grid-cols-3">
          <SelectField
            label="Status"
            value={filter.status ?? ''}
            onChange={(event) => onChange({ status: (event.target.value || undefined) as BuchungStatus | undefined })}
          >
            <option value="">Alle</option>
            {options.status.map((status) => (
              <option key={status} value={status}>
                {statusText(status)} – {statusHints[status]}
              </option>
            ))}
          </SelectField>
          <SelectField label="Partner" value={filter.partner ?? ''} onChange={(event) => onChange({ partner: event.target.value || undefined })}>
            <option value="">Alle</option>
            {options.partner.map((partner) => (
              <option key={partner.id} value={partner.id}>
                {partner.name}
              </option>
            ))}
          </SelectField>
          <SelectField label="Kategorie" value={filter.kategorie ?? ''} onChange={(event) => onChange({ kategorie: event.target.value || undefined })}>
            <option value="">Alle</option>
            {einnahmeKategorien.length > 0 ? (
              <optgroup label="Einnahmen">
                {einnahmeKategorien.map((kategorie) => (
                  <option key={kategorie.id} value={kategorie.id}>
                    {kategorie.name}
                  </option>
                ))}
              </optgroup>
            ) : null}
            {ausgabeKategorien.length > 0 ? (
              <optgroup label="Ausgaben">
                {ausgabeKategorien.map((kategorie) => (
                  <option key={kategorie.id} value={kategorie.id}>
                    {kategorie.name}
                  </option>
                ))}
              </optgroup>
            ) : null}
          </SelectField>
          <div className="sm:pb-1">
            <CheckField
              label="Nur ohne Beleg"
              hint="Beleg fehlt noch"
              checked={filter.ohneBeleg === true}
              onChange={(event) => onChange({ ohneBeleg: event.target.checked ? true : undefined })}
            />
          </div>
          <div className="sm:pb-1">
            <CheckField
              label="Nur unbezahlte"
              hint="Zahlung fehlt noch"
              checked={filter.unbezahlt === true}
              onChange={(event) => onChange({ unbezahlt: event.target.checked ? true : undefined })}
            />
          </div>
          <div className="sm:pb-1">
            <CheckField
              label="Nur ohne Bankzeile"
              hint="Über die Bank bezahlt, aber keine Bankzeile zugeordnet"
              checked={filter.ohneBankzeile === true}
              onChange={(event) => onChange({ ohneBankzeile: event.target.checked ? true : undefined })}
            />
          </div>
        </div>
      ) : null}

      {chips.length > 0 ? (
        <ul aria-label="Weitere aktive Filter" className="flex flex-wrap gap-2">
          {chips.map((chip) => (
            <li key={chip.key}>
              <button
                type="button"
                onClick={() => onChange({ [chip.key]: undefined })}
                className="inline-flex min-h-9 items-center gap-1.5 rounded-full border border-line-strong bg-surface py-1 pr-2.5 pl-3.5 text-sm font-medium hover:bg-sunken"
              >
                {chip.label}
                <X aria-hidden="true" className="size-4 text-ink-muted" />
                <span className="sr-only">, Filter entfernen</span>
              </button>
            </li>
          ))}
        </ul>
      ) : null}
    </div>
  )
}
