import { useEffect, useId, useRef, type ReactNode } from 'react'

/**
 * A modal window on top of the page, built on the browser's own dialog: focus stays inside,
 * Escape closes it. Render it only while it should be open.
 */
export function Dialog({ title, onClose, children }: { title: string; onClose: () => void; children: ReactNode }) {
  const ref = useRef<HTMLDialogElement>(null)
  const titleId = useId()

  useEffect(() => {
    // No close() on clean-up: removing the element closes it, and an explicit close would
    // report "closed" to the parent while React re-runs effects during development.
    const dialog = ref.current
    if (dialog && !dialog.open) dialog.showModal()
  }, [])

  return (
    <dialog
      ref={ref}
      aria-labelledby={titleId}
      onClose={onClose}
      onClick={(event) => {
        // A click on the dimmed area around the window closes it; clicks inside land on children.
        if (event.target === ref.current) onClose()
      }}
    >
      <div className="dialog-body">
        <div className="dialog-header">
          <h2 id={titleId}>{title}</h2>
          <button type="button" className="quiet dialog-close" onClick={onClose} aria-label="Schließen">
            ✕
          </button>
        </div>
        {children}
      </div>
    </dialog>
  )
}
