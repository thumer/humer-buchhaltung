import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import { useDeferredValue, useMemo, useRef, useState } from 'react'
import { buchungenJahrQuery, moeglicheDoppelteQuery } from '../../api/buchungen.ts'
import { useBereiche } from '../../app/bereiche.ts'
import { useJahr, useMandantId } from '../../app/mandantContext.ts'
import { Button, TextButton } from '../../ui/Button.tsx'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import { Stat } from '../../ui/Figures.tsx'
import { formatCount } from '../../ui/format.ts'
import { Kbd, keyShortcuts, useHotkey } from '../../ui/Keyboard.tsx'
import { Amount, PageHeader } from '../../ui/Layout.tsx'
import type { TableSort } from '../../ui/Table.tsx'
import type { EchteBuchung } from '../buchung/echteDaten.ts'
import { inZeitraum, meldezeitraeumeDesJahres, summeEinzelposten } from '../calc.ts'
import { EinzelpostenDialog } from '../components/EinzelpostenDialog.tsx'
import { statusText } from '../components/StatusBadge.tsx'
import type { BuchungArt, BuchungStatus, Einzelposten, Kategorie, Partner, Position } from '../model.ts'
import { prototypRoutes } from '../routes.ts'
import { buchungStatus, type BuchungenSuche } from '../search.ts'
import { BuchungenFilter, wholeYear, type FilterCounts, type FilterOptions } from './buchungen/BuchungenFilter.tsx'
import { BuchungenLegend } from './buchungen/BuchungenLegend.tsx'
import { BuchungenTable, type SumKey } from './buchungen/BuchungenTable.tsx'
import { buildRows, doppeltHinweise, filterRows, nachDatum, postenDerZeilen, signed, sortAus, sortierungAus, type BuchungRow, type FilterContext } from './buchungen/list.ts'

type StatKey = 'einnahmen' | 'ausgaben' | 'differenz'

const filterKeys = ['zeitraum', 'art', 'status', 'partner', 'kategorie', 'suche', 'ohneBeleg', 'unbezahlt', 'ohneBankzeile'] as const satisfies readonly (keyof BuchungenSuche)[]

/** Partners and Kategorien that occur in the year, named as the server sent them with the Buchungen. */
function namenAus(buchungen: readonly EchteBuchung[]): { partner: Partner[]; kategorien: Kategorie[] } {
  const partner = new Map<string, Partner>()
  const kategorien = new Map<string, Kategorie>()
  for (const buchung of buchungen) {
    partner.set(buchung.partnerId, { id: buchung.partnerId, name: buchung.partnerName || 'Unbekannter Partner', anschrift: [] })
    for (const position of buchung.positionen) {
      const art: BuchungArt = buchung.art
      kategorien.set(position.kategorieId, { id: position.kategorieId, name: buchung.kategorieNamen[position.kategorieId] || 'Ohne Kategorie', art, nichtAnsetzbar: false })
    }
  }
  return { partner: [...partner.values()], kategorien: [...kategorien.values()].sort((a, b) => a.name.localeCompare(b.name, 'de-AT')) }
}

/**
 * The Buchungsliste: every income and expense of the year as a list like the familiar Excel
 * sheets, with filters kept in the address, the sums of exactly what is shown, and every sum
 * opening the positions it is made of. The Buchungen of the year come from the server; filters,
 * search, order and the display sums stay in the browser.
 */
export function BuchungenPage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  // Without UVA in the year (Kleinunternehmer, no Unternehmer) no Vorsteuer is deducted: what counts is the amount with
  // its Umsatzsteuer, and there is no quarter to report. The figures and words follow that.
  const bereiche = useBereiche(mandantId, jahr)
  const ohneUva = !bereiche.uva
  // A private person without a business: the Arbeitnehmerveranlagung decides what counts, not a Gewinn.
  const ohneBetrieb = bereiche.veranlagung && !bereiche.betrieb
  const search = prototypRoutes.buchungen.useSearch()
  const navigateList = prototypRoutes.buchungen.useNavigate()
  const navigate = useNavigate()
  const jahresliste = useQuery(buchungenJahrQuery(mandantId, jahr))
  const allRows = useMemo(() => (jahresliste.data ? buildRows(jahresliste.data.buchungen) : []), [jahresliste.data])
  // Which rows may count one business case twice, as the server finds the pairs; without an answer the rows show no mark.
  const moeglicheDoppelte = useQuery(moeglicheDoppelteQuery(mandantId, jahr))
  const doppelte = useMemo(() => doppeltHinweise(moeglicheDoppelte.data?.paare ?? []), [moeglicheDoppelte.data])
  const paarAnzahl = moeglicheDoppelte.data?.paare.length ?? 0
  const nichtDoppeltAnzahl = moeglicheDoppelte.data?.nichtDoppelt.length ?? 0
  const namen = useMemo(() => namenAus(allRows.map((row) => row.buchung)), [allRows])

  const [openSum, setOpenSum] = useState<SumKey | StatKey | null>(null)
  const searchField = useRef<HTMLInputElement>(null)

  const filter: BuchungenSuche = useMemo(
    () => ({
      zeitraum: search.zeitraum,
      art: search.art,
      status: search.status,
      partner: search.partner,
      kategorie: search.kategorie,
      suche: search.suche,
      ohneBeleg: search.ohneBeleg,
      unbezahlt: search.unbezahlt,
      ohneBankzeile: search.ohneBankzeile,
    }),
    [search.zeitraum, search.art, search.status, search.partner, search.kategorie, search.suche, search.ohneBeleg, search.unbezahlt, search.ohneBankzeile],
  )
  // Typing in the search stays smooth with long lists: the rows follow a moment later.
  const shownFilter = useDeferredValue(filter)

  const zeitraeume = useMemo(() => meldezeitraeumeDesJahres(jahr), [jahr])
  // A quarter of another year (the year was switched with a quarter chosen) counts as the whole year.
  const zeitraum = zeitraeume.find((entry) => entry.id === filter.zeitraum)
  const shownZeitraum = zeitraeume.find((entry) => entry.id === shownFilter.zeitraum)
  const zeitraumLabel = zeitraum?.bezeichnung ?? `Jahr ${jahr}`

  const kategorieNamen = useMemo(() => new Map(namen.kategorien.map((kategorie) => [kategorie.id, kategorie.name])), [namen])
  const context: FilterContext = useMemo(() => ({ zeitraum: shownZeitraum }), [shownZeitraum])

  const shown = useMemo(() => filterRows(allRows, shownFilter, context), [allRows, shownFilter, context])
  const sort = sortAus(search.sortierung)

  const counts: FilterCounts = useMemo(() => {
    const ohneZeitraum = filterRows(allRows, shownFilter, context, 'zeitraum')
    const ohneArt = filterRows(allRows, shownFilter, context, 'art')
    return {
      zeitraum: Object.fromEntries([
        [wholeYear, ohneZeitraum.length],
        ...zeitraeume.map((entry) => [entry.id, ohneZeitraum.filter((row) => inZeitraum(row.buchung.periodenTag, entry.von, entry.bis)).length]),
      ]),
      art: {
        alle: ohneArt.length,
        Einnahme: ohneArt.filter((row) => row.buchung.art === 'Einnahme').length,
        Ausgabe: ohneArt.filter((row) => row.buchung.art === 'Ausgabe').length,
      },
    }
  }, [allRows, shownFilter, context, zeitraeume])

  const options: FilterOptions = useMemo(() => {
    const used = (ids: Set<string>, selected: string | undefined) => (id: string) => ids.has(id) || id === selected
    const partnerIds = new Set(allRows.map((row) => row.buchung.partnerId))
    const kategorieIds = new Set(allRows.flatMap((row) => row.buchung.positionen.map((position) => position.kategorieId)))
    const status = new Set<BuchungStatus>(allRows.map((row) => row.buchung.status))
    if (filter.status) status.add(filter.status)
    return {
      zeitraeume,
      status: buchungStatus.filter((entry) => status.has(entry)),
      partner: namen.partner.filter((partner) => used(partnerIds, filter.partner)(partner.id)).sort((a, b) => a.name.localeCompare(b.name, 'de-AT')),
      kategorien: namen.kategorien.filter((kategorie) => used(kategorieIds, filter.kategorie)(kategorie.id)),
    }
  }, [allRows, namen, zeitraeume, filter.status, filter.partner, filter.kategorie])

  // Every sum on this page is the sum of its Einzelposten, built from exactly the positions shown:
  // plain display sums of what the server sent, added in whole cents.
  const posten = useMemo(() => {
    const of = (betragVon: (buchung: EchteBuchung, position: Position) => number | undefined) => postenDerZeilen(shown, betragVon)
    const netto = of((buchung, position) => signed(buchung.art, position.netto))
    // The three figures above the list: net, or for a Mandant without Vorsteuer the amounts with their Umsatzsteuer.
    const betrag = (position: Position) => (ohneUva ? position.brutto : position.netto)
    return {
      einnahmen: of((buchung, position) => (buchung.art === 'Einnahme' ? betrag(position) : undefined)),
      ausgaben: of((buchung, position) => (buchung.art === 'Ausgabe' ? signed(buchung.art, betrag(position)) : undefined)),
      differenz: ohneUva ? of((buchung, position) => signed(buchung.art, position.brutto)) : netto,
      netto,
      // Positions without tax (feed-in, insurance) add nothing and would only lengthen the list.
      ust: of((buchung, position) => (position.ust === 0 ? undefined : signed(buchung.art, position.ust))),
      brutto: of((buchung, position) => signed(buchung.art, position.brutto)),
    } satisfies Record<SumKey | StatKey, Einzelposten[]>
  }, [shown, ohneUva])

  const sums = useMemo(
    () => ({ netto: summeEinzelposten(posten.netto), ust: summeEinzelposten(posten.ust), brutto: summeEinzelposten(posten.brutto) }),
    [posten],
  )

  // What lacks a Beleg is counted like on the start page: the gross amounts of the documents added
  // up, income and expense alike. Income minus expense would say nothing about what is missing.
  const ohneBelegBrutto = useMemo(() => (filter.ohneBeleg ? summeEinzelposten(postenDerZeilen(shown, (_, position) => position.brutto)) : 0), [filter.ohneBeleg, shown])

  const partnerName = namen.partner.find((partner) => partner.id === filter.partner)?.name
  const kategorieName = filter.kategorie ? kategorieNamen.get(filter.kategorie) : undefined
  const filtered = filterKeys.some((key) => filter[key] !== undefined && !(key === 'zeitraum' && !zeitraum))

  /** The active filters in words, for the empty list and the sum dialogs. */
  const filterWords = [
    zeitraum?.bezeichnung,
    filter.art === 'Einnahme' ? 'nur Einnahmen' : filter.art === 'Ausgabe' ? 'nur Ausgaben' : undefined,
    filter.status ? `Status ${statusText(filter.status)}` : undefined,
    filter.partner ? `Partner ${partnerName ?? 'unbekannt'}` : undefined,
    filter.kategorie ? `Kategorie ${kategorieName ?? 'unbekannt'}` : undefined,
    filter.suche ? `Suche „${filter.suche.trim()}“` : undefined,
    filter.ohneBeleg ? 'nur ohne Beleg' : undefined,
    filter.unbezahlt ? 'nur unbezahlte' : undefined,
    filter.ohneBankzeile ? 'nur über die Bank bezahlte ohne Bankzeile' : undefined,
  ].filter((word) => word !== undefined)

  // A new choice of filters ends the marking of the Buchung just saved.
  function changeFilter(patch: Partial<BuchungenSuche>) {
    void navigateList({ to: '.', search: (previous) => ({ ...previous, ...patch, markiert: undefined }), replace: true })
  }

  function resetFilters() {
    void navigateList({ to: '.', search: (previous) => ({ jahr: previous.jahr, sortierung: previous.sortierung }), replace: true })
  }

  function changeSort(next: TableSort) {
    void navigateList({ to: '.', search: (previous) => ({ ...previous, sortierung: sortierungAus(next) }), replace: true })
  }

  function openBuchung(row: BuchungRow) {
    void navigate({ to: '/m/$mandantId/buchungen/$buchungId', params: { mandantId, buchungId: row.buchung.id } })
  }

  function newBuchung() {
    void navigate({ to: '/m/$mandantId/buchungen/neu', params: { mandantId }, search: filter.art ? { art: filter.art } : {} })
  }

  useHotkey('n', newBuchung)
  useHotkey('/', () => searchField.current?.focus())

  const sorted = sort.key !== nachDatum.key || sort.descending !== nachDatum.descending
  const loading = jahresliste.isPending
  const error = jahresliste.error

  const einnahmen = shown.filter((row) => row.buchung.art === 'Einnahme').length
  const ausgaben = shown.length - einnahmen
  const hidden = (art: 'Einnahme' | 'Ausgabe') => filter.art !== undefined && filter.art !== art

  const dialog = openSum ? sumDialog(openSum) : null

  function sumDialog(key: SumKey | StatKey) {
    const titles: Record<SumKey | StatKey, string> = {
      einnahmen: ohneUva ? 'Einnahmen laut Beleg' : 'Einnahmen netto',
      ausgaben: ohneUva ? 'Ausgaben mit Umsatzsteuer' : 'Ausgaben netto',
      differenz: ohneUva ? 'Einnahmen minus Ausgaben, mit Umsatzsteuer' : 'Einnahmen minus Ausgaben, netto',
      netto: 'Summe netto',
      ust: 'Summe Umsatzsteuer',
      brutto: 'Summe brutto',
    }
    const sign = key === 'einnahmen' ? 'Jede Position der angezeigten Einnahmen.' : key === 'ausgaben' ? 'Jede Position der angezeigten Ausgaben, mit Minus.' : 'Jede Position der angezeigten Buchungen; Ausgaben mit Minus.'
    const description = filterWords.length > 0 ? `${sign} Filter: ${filterWords.join(', ')}.` : sign
    return { title: `${titles[key]} – ${zeitraumLabel}`, description, posten: posten[key] }
  }

  return (
    <>
      <PageHeader
        title="Buchungen"
        lead={`Alle Einnahmen und Ausgaben ${jahr} in Listenform. Jede Summe zeigt auf Klick, woraus sie besteht.`}
        actions={
          <Button variant="primary" onClick={newBuchung} aria-keyshortcuts={keyShortcuts('n')}>
            Neue Buchung <Kbd combo="n" />
          </Button>
        }
      />

      {loading ? (
        <Loading className="mt-8">Buchungen werden geladen …</Loading>
      ) : error ? (
        <Notice kind="error" className="mt-8">
          Die Buchungen ließen sich nicht laden: {error.message}
        </Notice>
      ) : (
        <div className="mt-8 grid gap-5">
          <div className="grid gap-3 sm:grid-cols-3">
            <Stat
              size="sm"
              label={ohneUva ? 'Einnahmen laut Beleg' : 'Einnahmen netto'}
              amount={summeEinzelposten(posten.einnahmen)}
              sub={hidden('Einnahme') ? 'Durch den Filter ausgeblendet' : formatCount(einnahmen, 'Buchung', 'Buchungen')}
              onOpen={() => setOpenSum('einnahmen')}
            />
            <Stat
              size="sm"
              label={ohneUva ? 'Ausgaben mit Umsatzsteuer' : 'Ausgaben netto'}
              amount={summeEinzelposten(posten.ausgaben)}
              sub={hidden('Ausgabe') ? 'Durch den Filter ausgeblendet' : formatCount(ausgaben, 'Buchung', 'Buchungen')}
              onOpen={() => setOpenSum('ausgaben')}
            />
            <Stat
              size="sm"
              label={ohneUva ? 'Differenz' : 'Differenz netto'}
              amount={summeEinzelposten(posten.differenz)}
              sub={
                ohneBetrieb
                  ? 'Mit Umsatzsteuer, weil es keine Vorsteuer gibt. Die Summe dieser Liste – was davon zählt (der berufliche Teil, im Jahr der Zahlung), rechnet die Arbeitnehmerveranlagung.'
                  : ohneUva
                    ? 'Mit Umsatzsteuer, weil keine Vorsteuer abgezogen wird. Die Summe dieser Liste, nicht der Gewinn – Privatanteile und Abschreibung rechnet die Einnahmen-Ausgaben-Rechnung.'
                    : 'Die Summe dieser Liste, nicht der Gewinn – dort zählen Anlagen über die Abschreibung.'
              }
              onOpen={() => setOpenSum('differenz')}
            />
          </div>

          <BuchungenFilter
            filter={filter}
            zeitraumId={zeitraum?.id ?? wholeYear}
            counts={counts}
            options={options}
            partnerName={partnerName}
            kategorieName={kategorieName}
            searchRef={searchField}
            onChange={changeFilter}
          />

          <div className="grid gap-2">
            {/* One way to the page, and only when there is something on it: pairs to decide, or pairs once called not double. */}
            {paarAnzahl > 0 ? (
              <p>
                <Link to="/m/$mandantId/buchungen/doppelte" params={{ mandantId }}>
                  {formatCount(paarAnzahl, 'mögliches Doppel', 'mögliche Doppelte')} – ansehen
                </Link>
              </p>
            ) : nichtDoppeltAnzahl > 0 ? (
              <p className="text-sm text-ink-muted">
                Keine möglichen Doppelten.{' '}
                <Link to="/m/$mandantId/buchungen/doppelte" params={{ mandantId }}>
                  {formatCount(nichtDoppeltAnzahl, 'Paar', 'Paare')} als „nicht doppelt“ entschieden – ansehen
                </Link>
              </p>
            ) : null}
            <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
              <div className="flex flex-wrap items-baseline gap-x-3 gap-y-1">
                <p role="status" className="text-ink-muted">
                  {filtered ? `${formatCount(shown.length, 'Buchung', 'Buchungen')} von ${allRows.length} angezeigt` : `${formatCount(allRows.length, 'Buchung', 'Buchungen')} im Jahr ${jahr}`}
                </p>
                {sorted ? <TextButton onClick={() => changeSort(nachDatum)}>Wieder nach Datum</TextButton> : null}
              </div>
              {/* With nothing shown, the empty list itself offers the way out. */}
              {filtered && shown.length > 0 ? <TextButton onClick={resetFilters}>Filter zurücksetzen</TextButton> : null}
            </div>
            {filter.ohneBeleg && shown.length > 0 ? (
              <p className="text-ink-muted">
                Ohne Beleg: zusammen <Amount value={ohneBelegBrutto} /> brutto, Einnahmen und Ausgaben zusammengezählt. Der Beleg lässt sich in der Buchung
                nachreichen.
              </p>
            ) : null}
            <BuchungenTable
              ohneUva={ohneUva}
              rows={shown}
              sums={sums}
              sort={sort}
              onSortChange={changeSort}
              markiert={search.markiert}
              onOpen={openBuchung}
              onOpenSum={setOpenSum}
              doppelte={doppelte}
              empty={
                allRows.length === 0 ? (
                  <>Im Jahr {jahr} gibt es noch keine Buchungen. Mit „Neue Buchung“ legen Sie die erste an.</>
                ) : (
                  <span className="grid justify-items-center gap-3">
                    <span>
                      Keine Buchung passt zu: <span className="font-semibold text-ink">{filterWords.join(', ')}</span>.
                    </span>
                    <Button size="sm" onClick={resetFilters}>
                      Filter zurücksetzen
                    </Button>
                  </span>
                )
              }
            />
          </div>

          <BuchungenLegend ohneUva={ohneUva} />
        </div>
      )}

      {dialog ? <EinzelpostenDialog title={dialog.title} description={dialog.description} posten={dialog.posten} onClose={() => setOpenSum(null)} /> : null}
    </>
  )
}
