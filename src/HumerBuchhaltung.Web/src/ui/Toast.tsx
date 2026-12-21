import { X } from 'lucide-react'
import { Toast as Radix } from 'radix-ui'
import { createContext, useCallback, useContext, useRef, useState, type ReactNode } from 'react'

export interface ToastOptions {
  /** What just happened, in a few words: "Buchung bestätigt." */
  text: string
  /** Offers „Rückgängig“; called when it is chosen. */
  undo?: () => void
  /** Offers the way to what was just made, such as „Ansehen“; instead of `undo`, never beside it. */
  action?: { label: string; onSelect: () => void }
}

type ShowToast = (options: ToastOptions) => void

const ToastContext = createContext<ShowToast | null>(null)

interface Entry extends ToastOptions {
  id: number
}

// More would cover the page; the oldest give way.
const maxVisible = 3

/**
 * Short messages at the bottom of the screen after something was done, mounted once around
 * the application. They are read politely, stay a few seconds and wait while the pointer or
 * the focus is on them; F8 jumps to them. With `undo` they offer „Rückgängig“: the way to
 * undo instead of asking „Sind Sie sicher?“ beforehand.
 */
export function ToastProvider({ children }: { children: ReactNode }) {
  const [toasts, setToasts] = useState<Entry[]>([])
  const nextId = useRef(0)

  const show = useCallback<ShowToast>((options) => {
    const id = ++nextId.current
    setToasts((current) => [...current, { ...options, id }].slice(-maxVisible))
  }, [])

  return (
    <ToastContext value={show}>
      <Radix.Provider label="Meldung" swipeDirection="right">
        {children}
        {toasts.map((toast) => (
          <ToastItem key={toast.id} toast={toast} onClosed={() => setToasts((current) => current.filter((entry) => entry.id !== toast.id))} />
        ))}
        <Radix.Viewport
          label="Meldungen ({hotkey})"
          // Stands above a BottomBar while one is shown, so that a message never covers its actions.
          className="pointer-events-none fixed inset-x-0 bottom-(--bottom-bar-height,0px) z-60 mx-auto flex w-full max-w-md flex-col gap-2 p-4 pb-[max(1rem,env(safe-area-inset-bottom))] transition-[bottom] duration-200 motion-reduce:transition-none"
        />
      </Radix.Provider>
    </ToastContext>
  )
}

function ToastItem({ toast, onClosed }: { toast: Entry; onClosed: () => void }) {
  return (
    <Radix.Root
      type="background"
      // Long enough to read the message and reach „Rückgängig“ or the way there.
      duration={toast.undo || toast.action ? 8000 : 5000}
      onOpenChange={(open) => {
        if (!open) onClosed()
      }}
      className={
        'pointer-events-auto flex min-h-13 items-center gap-2 rounded-card bg-ink py-1.5 pr-1.5 pl-4 text-canvas shadow-xl ' +
        'transition-[opacity,translate] duration-200 starting:translate-y-2 starting:opacity-0 motion-reduce:transition-none ' +
        'data-[swipe=cancel]:translate-x-0 data-[swipe=end]:translate-x-(--radix-toast-swipe-end-x) data-[swipe=move]:translate-x-(--radix-toast-swipe-move-x) data-[swipe=move]:transition-none'
      }
    >
      <Radix.Description className="flex-1 py-1.5 [overflow-wrap:anywhere]">{toast.text}</Radix.Description>
      {toast.undo ? (
        <Radix.Action
          altText="Mit F8 zur Meldung springen und „Rückgängig“ wählen."
          onClick={toast.undo}
          className="min-h-10 shrink-0 rounded-control px-3 font-semibold underline underline-offset-[3px] hover:bg-surface/15 focus-visible:outline-canvas"
        >
          Rückgängig
        </Radix.Action>
      ) : toast.action ? (
        <Radix.Action
          altText={`Mit F8 zur Meldung springen und „${toast.action.label}“ wählen.`}
          onClick={toast.action.onSelect}
          className="min-h-10 shrink-0 rounded-control px-3 font-semibold underline underline-offset-[3px] hover:bg-surface/15 focus-visible:outline-canvas"
        >
          {toast.action.label}
        </Radix.Action>
      ) : null}
      <Radix.Close
        aria-label="Meldung schließen"
        className="grid size-10 shrink-0 place-items-center rounded-control text-canvas/75 hover:bg-surface/15 hover:text-canvas focus-visible:outline-canvas"
      >
        <X aria-hidden="true" className="size-5" />
      </Radix.Close>
    </Radix.Root>
  )
}

/**
 * Returns the function that shows a message: `toast({ text: 'Buchung bestätigt.', undo })`.
 * Needs the ToastProvider, which `main.tsx` puts around the application.
 */
export function useToast(): ShowToast {
  const show = useContext(ToastContext)
  if (!show) {
    throw new Error('useToast needs a ToastProvider above it.')
  }
  return show
}
