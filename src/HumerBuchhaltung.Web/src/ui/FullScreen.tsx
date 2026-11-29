import { X } from 'lucide-react'
import { Dialog as Radix } from 'radix-ui'
import { useState, type ReactNode } from 'react'
import { cx } from './cx.ts'

/**
 * A view over the whole screen, for work that needs every pixel: the camera, adjusting the
 * corners of a photo. Like the dialog, focus stays inside, Escape closes it and focus returns
 * to where it came from. The title stands in a slim bar at the top with the close button;
 * `actions` sit at the bottom within reach of the thumb, clear of the home indicator.
 * `tone="camera"` is dark in both themes. Render it only while it should be open.
 */
export function FullScreen({
  title,
  description,
  onClose,
  tone = 'default',
  headerEnd,
  actions,
  children,
}: {
  title: string
  /** Read by screen readers when the view opens. */
  description: string
  onClose: () => void
  tone?: 'default' | 'camera'
  /** Beside the title, before the close button: a switch or a small choice. */
  headerEnd?: ReactNode
  actions?: ReactNode
  children: ReactNode
}) {
  const [cameFrom] = useState(() => (document.activeElement instanceof HTMLElement ? document.activeElement : null))
  const camera = tone === 'camera'

  return (
    <Radix.Root
      open
      onOpenChange={(open) => {
        if (!open) onClose()
      }}
    >
      <Radix.Portal>
        <Radix.Content
          onCloseAutoFocus={(event) => {
            event.preventDefault()
            const focused = document.activeElement
            if ((focused === null || focused === document.body) && cameFrom?.isConnected) cameFrom.focus()
          }}
          className={cx(
            'fixed inset-0 z-50 flex flex-col overscroll-contain',
            'pt-[env(safe-area-inset-top)] pr-[env(safe-area-inset-right)] pl-[env(safe-area-inset-left)]',
            camera ? 'bg-camera text-camera-ink' : 'bg-canvas text-ink',
          )}
        >
          <div className="flex min-h-14 shrink-0 items-center gap-2 px-2 sm:px-4">
            <Radix.Close
              aria-label="Schließen"
              className={cx(
                'grid size-11 shrink-0 place-items-center rounded-control',
                camera ? 'hover:bg-camera-ink/15 focus-visible:outline-camera-ink' : 'text-ink-muted hover:bg-sunken',
              )}
            >
              <X aria-hidden="true" className="size-6" />
            </Radix.Close>
            <Radix.Title className="min-w-0 flex-1 truncate text-lg font-semibold">{title}</Radix.Title>
            <Radix.Description className="sr-only">{description}</Radix.Description>
            {headerEnd}
          </div>
          <div className="relative min-h-0 flex-1">{children}</div>
          {actions ? (
            <div
              className={cx(
                'shrink-0 px-3 pt-3 pb-[max(0.75rem,env(safe-area-inset-bottom))] sm:px-6',
                camera ? '' : 'border-t border-line bg-surface',
              )}
            >
              {actions}
            </div>
          ) : null}
        </Radix.Content>
      </Radix.Portal>
    </Radix.Root>
  )
}
