import { X } from 'lucide-react'
import { Dialog as Radix } from 'radix-ui'
import { useState, type ReactNode } from 'react'
import { cx } from './cx.ts'

const sizes = {
  // A question or a short form.
  md: 'max-w-lg',
  // A form with two columns.
  lg: 'max-w-2xl',
  // A list of items, such as the Buchungen behind a sum.
  xl: 'max-w-4xl',
} as const

/**
 * A window on top of the page. Focus stays inside, Escape and a click beside it close it,
 * and focus returns to the element it came from. Render it only while it should be open.
 *
 * Should that element be gone by then (the action in the dialog removed it), the page puts
 * the focus where it makes sense; the dialog does not take it away from there again.
 */
export function Dialog({
  title,
  description,
  onClose,
  size,
  wide,
  children,
}: {
  title: string
  description?: ReactNode
  onClose: () => void
  size?: keyof typeof sizes
  /** The same as `size="lg"`. */
  wide?: boolean
  children: ReactNode
}) {
  // Taken while rendering, before Radix moves the focus into the dialog. Radix itself would
  // return it to a trigger, and these dialogs have none: they are opened by the page.
  const [cameFrom] = useState(() => (document.activeElement instanceof HTMLElement ? document.activeElement : null))

  return (
    <Radix.Root
      open
      onOpenChange={(open) => {
        if (!open) onClose()
      }}
    >
      <Radix.Portal>
        <Radix.Overlay className="fixed inset-0 z-40 bg-overlay" />
        <Radix.Content
          onCloseAutoFocus={(event) => {
            event.preventDefault()
            const focused = document.activeElement
            const unclaimed = focused === null || focused === document.body
            if (unclaimed && cameFrom?.isConnected) cameFrom.focus()
          }}
          className={cx(
            'fixed top-1/2 left-1/2 z-50 max-h-[calc(100dvh-2rem)] w-[calc(100%-2rem)] -translate-x-1/2 -translate-y-1/2',
            'overflow-y-auto rounded-card border border-line bg-surface p-5 shadow-2xl sm:p-6',
            sizes[size ?? (wide ? 'lg' : 'md')],
          )}
        >
          <div className="flex items-start justify-between gap-4">
            <Radix.Title className="pt-1.5 text-xl leading-snug font-semibold [overflow-wrap:anywhere]">{title}</Radix.Title>
            <Radix.Close
              aria-label="Schließen"
              className="grid size-11 shrink-0 place-items-center rounded-control text-ink-muted hover:bg-sunken hover:text-ink"
            >
              <X aria-hidden="true" className="size-5" />
            </Radix.Close>
          </div>
          {description ? (
            <Radix.Description className="mt-2 text-ink-muted">{description}</Radix.Description>
          ) : (
            <Radix.Description className="sr-only">{title}</Radix.Description>
          )}
          <div className="mt-5">{children}</div>
        </Radix.Content>
      </Radix.Portal>
    </Radix.Root>
  )
}

/** The row of buttons that ends a dialog: the main action on the right, on a phone full width. */
export function DialogActions({ children, className }: { children: ReactNode; className?: string }) {
  return <div className={cx('mt-6 flex flex-wrap justify-end gap-2 max-sm:[&>button]:flex-1', className)}>{children}</div>
}
