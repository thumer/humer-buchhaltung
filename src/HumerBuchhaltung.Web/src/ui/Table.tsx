import { ArrowDown, ArrowUp, ArrowUpDown } from 'lucide-react'
import { useEffect, useRef, useState, type KeyboardEvent, type MouseEvent, type ReactNode } from 'react'
import { cx } from './cx.ts'

export interface Column<Row> {
  /** Unique within the table. */
  key: string
  header: ReactNode
  cell: (row: Row) => ReactNode
  /** Amounts and other numbers go to the right, so that digits line up. */
  align?: 'left' | 'right'
  /** Shown in the footer, for example a sum. */
  footer?: ReactNode
  /** Left out on a phone, where only the essential columns fit. */
  hideOnPhone?: boolean
  /** Makes the column sortable: its header becomes a button. Ascending order; equal rows keep their order. */
  compare?: (a: Row, b: Row) => number
  /** Sorted first with the largest on top, as one looks for large amounts when checking. */
  firstDescending?: boolean
  /** Said instead of the header when it is not plain text: "Netto", "Belegdatum". */
  sortLabel?: string
}

/** The column the rows are sorted by; without one they keep the order they were given in. */
export interface TableSort {
  key: string
  descending: boolean
}

/** A row drawn quieter than the others, for example a fully depreciated Wirtschaftsgut. */
export type RowTone = 'quiet'

/** Rows that can be ticked, to act on several at once. */
export interface RowSelection<Row> {
  /** Keys (`rowKey`) of the ticked rows. */
  selected: ReadonlySet<string>
  onSelectedChange: (selected: Set<string>) => void
  /** Names the row for its checkbox: „Netzkosten Oktober auswählen“. */
  rowLabel: (row: Row) => string
}

// Clicks on these inside a row belong to them, not to the row.
const ownClick = 'a, button, input, select, textarea, label, summary'

/**
 * A table of records. Calm by default; `dense` packs more rows on the screen for long lists
 * such as the Buchungsliste. With `onOpen` a row opens its record on click or Enter.
 *
 * With `onOpen` or `selection` the rows are one stop for Tab: the arrow keys, Home and End
 * move between them. With `selection` a checkbox column appears; Space ticks the row with
 * the focus, Shift with a click or Space ticks everything up to the row ticked last, and
 * „Alle auswählen“ ticks exactly the rows shown (or clears the selection). `current` marks
 * the row that is open next to the table, or the one just saved.
 *
 * Columns with `compare` sort: their header is a button (Tab, Enter), chosen again it turns
 * the direction, and `aria-sort` tells screen readers. Pass `sort` and `onSortChange` to keep
 * the order elsewhere, for example in the address; otherwise the table keeps it itself.
 */
export function DataTable<Row>({
  columns,
  rows,
  rowKey,
  caption,
  dense,
  onOpen,
  selection,
  current,
  revealCurrent,
  rowTone,
  sort: sortGiven,
  onSortChange,
  empty = 'Keine Einträge.',
}: {
  columns: Column<Row>[]
  rows: Row[]
  rowKey: (row: Row) => string
  /** Says what the table lists; read by screen readers. */
  caption: string
  dense?: boolean
  onOpen?: (row: Row) => void
  selection?: RowSelection<Row>
  /** Key of the row that is shown or worked on right now. */
  current?: string
  /** Scrolls the `current` row into view and gives it the focus when it appears, for a row just saved. */
  revealCurrent?: boolean
  rowTone?: (row: Row) => RowTone | undefined
  sort?: TableSort | null
  onSortChange?: (sort: TableSort) => void
  /** Shown instead of rows when there are none. */
  empty?: ReactNode
}) {
  const [sortOwn, setSortOwn] = useState<TableSort | null>(null)
  const sort = onSortChange ? (sortGiven ?? null) : sortOwn
  const sortColumn = sort ? columns.find((column) => column.key === sort.key && column.compare) : undefined
  if (sortColumn?.compare && sort) {
    const compare = sortColumn.compare
    rows = [...rows].sort((a, b) => (sort.descending ? -compare(a, b) : compare(a, b)))
  }

  function sortBy(column: Column<Row>) {
    const next = sort?.key === column.key ? { key: column.key, descending: !sort.descending } : { key: column.key, descending: column.firstDescending ?? false }
    if (onSortChange) onSortChange(next)
    else setSortOwn(next)
  }

  const pad = dense ? 'px-3 py-1.5' : 'px-4 py-3'
  const hasFooter = columns.some((column) => column.footer !== undefined)
  const cellClass = (column: Column<Row>) =>
    cx(pad, column.align === 'right' && 'text-right tabular-nums', column.hideOnPhone && 'max-sm:hidden')
  const checkClass = cx(dense ? 'py-1.5 pr-1 pl-3' : 'py-3 pr-1 pl-4', 'w-px')

  const navigable = Boolean(onOpen || selection)
  const keys = rows.map(rowKey)
  const rowElements = useRef(new Map<string, HTMLTableRowElement>())
  // The row ticked last, where a range with Shift starts.
  const rangeStart = useRef<string | null>(null)

  // The row Tab comes to: where the focus was last, else the current row, else the first.
  const [focusKey, setFocusKey] = useState<string | null>(null)
  const [shownCurrent, setShownCurrent] = useState(current)
  if (current !== shownCurrent) {
    // A new current row, chosen elsewhere, becomes the row Tab comes to.
    setShownCurrent(current)
    setFocusKey(null)
  }
  const tabStop = focusKey !== null && keys.includes(focusKey) ? focusKey : current !== undefined && keys.includes(current) ? current : keys[0]

  const currentShown = current !== undefined && keys.includes(current)
  useEffect(() => {
    if (!revealCurrent || !currentShown || current === undefined) return
    const element = rowElements.current.get(current)
    element?.scrollIntoView({ block: 'center' })
    element?.focus({ preventScroll: true })
  }, [revealCurrent, current, currentShown])

  const allSelected = selection !== undefined && keys.length > 0 && keys.every((key) => selection.selected.has(key))
  const someSelected = selection !== undefined && keys.some((key) => selection.selected.has(key))

  function toggle(key: string, range: boolean) {
    if (!selection) return
    const next = new Set(selection.selected)
    const start = rangeStart.current
    if (range && start !== null && keys.includes(start)) {
      // Everything between takes the state of the row where the range starts.
      const [a, b] = [keys.indexOf(start), keys.indexOf(key)]
      const select = selection.selected.has(start)
      for (const between of keys.slice(Math.min(a, b), Math.max(a, b) + 1)) {
        if (select) next.add(between)
        else next.delete(between)
      }
    } else if (next.has(key)) {
      next.delete(key)
    } else {
      next.add(key)
    }
    rangeStart.current = key
    selection.onSelectedChange(next)
  }

  function focusRow(index: number) {
    const key = keys[Math.min(Math.max(index, 0), keys.length - 1)]
    if (key === undefined) return
    setFocusKey(key)
    rowElements.current.get(key)?.focus()
  }

  function onRowKeyDown(event: KeyboardEvent<HTMLTableRowElement>, row: Row, index: number) {
    if (event.target !== event.currentTarget) return
    const key = keys[index] ?? ''
    switch (event.key) {
      case 'ArrowDown':
        focusRow(index + 1)
        break
      case 'ArrowUp':
        focusRow(index - 1)
        break
      case 'Home':
        focusRow(0)
        break
      case 'End':
        focusRow(keys.length - 1)
        break
      case 'Enter':
        if (onOpen) onOpen(row)
        else toggle(key, false)
        break
      case ' ':
        if (!selection) return
        toggle(key, event.shiftKey)
        break
      default:
        return
    }
    event.preventDefault()
  }

  function onRowClick(event: MouseEvent<HTMLTableRowElement>, row: Row, key: string) {
    if (event.target instanceof Element && event.target.closest(ownClick)) return
    setFocusKey(key)
    if (onOpen) onOpen(row)
    else toggle(key, event.shiftKey)
  }

  return (
    <div className="overflow-x-auto rounded-card border border-line bg-surface">
      <table className={cx('w-full border-collapse text-left', dense && 'text-[0.9375rem]')}>
        <caption className="sr-only">{caption}</caption>
        <thead>
          <tr className="border-b border-line text-sm text-ink-muted">
            {selection ? (
              <th scope="col" className={checkClass}>
                <input
                  type="checkbox"
                  aria-label="Alle auswählen"
                  className="block size-5 accent-accent"
                  checked={allSelected}
                  ref={(element) => {
                    if (element) element.indeterminate = someSelected && !allSelected
                  }}
                  disabled={keys.length === 0}
                  onChange={() => {
                    rangeStart.current = null
                    selection.onSelectedChange(allSelected ? new Set() : new Set(keys))
                  }}
                />
              </th>
            ) : null}
            {columns.map((column) => {
              if (!column.compare) {
                return (
                  <th key={column.key} scope="col" className={cx(cellClass(column), 'font-medium whitespace-nowrap')}>
                    {column.header}
                  </th>
                )
              }
              const active = sort?.key === column.key
              const Icon = !active ? ArrowUpDown : sort.descending ? ArrowDown : ArrowUp
              return (
                <th
                  key={column.key}
                  scope="col"
                  aria-sort={active ? (sort.descending ? 'descending' : 'ascending') : 'none'}
                  className={cx(cellClass(column), 'font-medium whitespace-nowrap')}
                >
                  <button
                    type="button"
                    onClick={() => sortBy(column)}
                    className={cx(
                      '-mx-1.5 inline-flex items-center gap-1 rounded px-1.5 py-0.5 font-medium hover:bg-sunken hover:text-ink',
                      column.align === 'right' && 'flex-row-reverse',
                      active && 'text-ink',
                    )}
                  >
                    {column.header}
                    <Icon aria-hidden="true" className={cx('size-3.5 shrink-0', !active && 'text-ink-faint')} />
                    <span className="sr-only">{active ? '' : `, nach ${column.sortLabel ?? (typeof column.header === 'string' ? column.header : 'dieser Spalte')} sortieren`}</span>
                  </button>
                </th>
              )
            })}
          </tr>
        </thead>
        <tbody className="divide-y divide-line">
          {rows.length === 0 ? (
            <tr>
              <td colSpan={columns.length + (selection ? 1 : 0)} className="px-4 py-8 text-center text-ink-muted">
                {empty}
              </td>
            </tr>
          ) : null}
          {rows.map((row, index) => {
            const key = keys[index] ?? ''
            const selected = selection?.selected.has(key) ?? false
            const isCurrent = current === key
            return (
              <tr
                key={key}
                ref={(element) => {
                  if (element) rowElements.current.set(key, element)
                  else rowElements.current.delete(key)
                }}
                aria-current={isCurrent ? 'true' : undefined}
                className={cx(
                  rowTone?.(row) === 'quiet' && 'text-ink-muted',
                  selected ? 'bg-accent-soft' : isCurrent ? 'bg-sunken' : navigable && 'hover:bg-sunken',
                  isCurrent && 'shadow-[inset_3px_0_0_var(--color-accent)]',
                  navigable && 'cursor-pointer focus-visible:-outline-offset-2',
                )}
                tabIndex={navigable ? (key === tabStop ? 0 : -1) : undefined}
                onFocus={
                  navigable
                    ? (event) => {
                        if (event.target === event.currentTarget) setFocusKey(key)
                      }
                    : undefined
                }
                onClick={navigable ? (event) => onRowClick(event, row, key) : undefined}
                onKeyDown={navigable ? (event) => onRowKeyDown(event, row, index) : undefined}
              >
                {selection ? (
                  <td className={cx(checkClass, 'align-top')}>
                    {/* The rows carry the keyboard; the checkboxes are for pointer and screen reader. */}
                    <input
                      type="checkbox"
                      aria-label={`${selection.rowLabel(row)} auswählen`}
                      tabIndex={-1}
                      className={cx('block size-5 accent-accent', dense ? 'mt-px' : 'mt-0.5')}
                      checked={selected}
                      readOnly
                      onClick={(event) => {
                        setFocusKey(key)
                        toggle(key, event.shiftKey)
                      }}
                    />
                  </td>
                ) : null}
                {columns.map((column) => (
                  <td key={column.key} className={cx(cellClass(column), 'align-top')}>
                    {column.cell(row)}
                  </td>
                ))}
              </tr>
            )
          })}
        </tbody>
        {hasFooter ? (
          <tfoot>
            <tr className="border-t-2 border-line-strong font-semibold">
              {selection ? <td className={checkClass} /> : null}
              {columns.map((column) => (
                <td key={column.key} className={cellClass(column)}>
                  {column.footer}
                </td>
              ))}
            </tr>
          </tfoot>
        ) : null}
      </table>
    </div>
  )
}
