import type { ReactNode } from 'react'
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
}

/**
 * A table of records. Calm by default; `dense` packs more rows on the screen for long lists
 * such as the Buchungsliste. With `onOpen` a row opens its record on click or Enter.
 */
export function DataTable<Row>({
  columns,
  rows,
  rowKey,
  caption,
  dense,
  onOpen,
}: {
  columns: Column<Row>[]
  rows: Row[]
  rowKey: (row: Row) => string
  /** Says what the table lists; read by screen readers. */
  caption: string
  dense?: boolean
  onOpen?: (row: Row) => void
}) {
  const pad = dense ? 'px-3 py-1.5' : 'px-4 py-3'
  const hasFooter = columns.some((column) => column.footer !== undefined)
  const cellClass = (column: Column<Row>) =>
    cx(pad, column.align === 'right' && 'text-right tabular-nums', column.hideOnPhone && 'max-sm:hidden')

  return (
    <div className="overflow-x-auto rounded-card border border-line bg-surface">
      <table className={cx('w-full border-collapse text-left', dense && 'text-[0.9375rem]')}>
        <caption className="sr-only">{caption}</caption>
        <thead>
          <tr className="border-b border-line text-sm text-ink-muted">
            {columns.map((column) => (
              <th key={column.key} scope="col" className={cx(cellClass(column), 'font-medium whitespace-nowrap')}>
                {column.header}
              </th>
            ))}
          </tr>
        </thead>
        <tbody className="divide-y divide-line">
          {rows.map((row) => (
            <tr
              key={rowKey(row)}
              className={cx(onOpen && 'cursor-pointer hover:bg-sunken focus-visible:-outline-offset-2')}
              tabIndex={onOpen ? 0 : undefined}
              onClick={onOpen ? () => onOpen(row) : undefined}
              onKeyDown={
                onOpen
                  ? (event) => {
                      if (event.key === 'Enter' && event.target === event.currentTarget) onOpen(row)
                    }
                  : undefined
              }
            >
              {columns.map((column) => (
                <td key={column.key} className={cx(cellClass(column), 'align-top')}>
                  {column.cell(row)}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
        {hasFooter ? (
          <tfoot>
            <tr className="border-t-2 border-line-strong font-semibold">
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
