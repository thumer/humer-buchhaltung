import { useLayoutEffect, useRef, useState, type ReactNode } from 'react'
import { cx } from './cx.ts'

/** Height of the bar shown right now; the toasts stand above it (see Toast.tsx). */
const heightVariable = '--bottom-bar-height'

/**
 * Actions fixed to the bottom of the screen, within reach of the thumb: on a phone, for the
 * main action of a view that is longer than the screen. The bar keeps clear of the home
 * indicator, reserves its height at the end of the page so that nothing stays hidden under it,
 * and lifts the toasts above itself while it is shown. Show at most one at a time; render it
 * only where it is wanted (for example only on a phone).
 */
export function BottomBar({ label, className, children }: { label?: string; className?: string; children: ReactNode }) {
  const bar = useRef<HTMLDivElement>(null)
  const [height, setHeight] = useState(0)

  useLayoutEffect(() => {
    const element = bar.current
    if (!element) return
    const observer = new ResizeObserver(() => {
      const measured = element.offsetHeight
      setHeight(measured)
      document.documentElement.style.setProperty(heightVariable, `${measured}px`)
    })
    observer.observe(element)
    return () => {
      observer.disconnect()
      document.documentElement.style.removeProperty(heightVariable)
    }
  }, [])

  return (
    <>
      <div aria-hidden="true" style={{ height }} />
      <div
        ref={bar}
        role={label ? 'region' : undefined}
        aria-label={label}
        className={cx(
          'fixed inset-x-0 bottom-0 z-20 max-h-[70dvh] overflow-y-auto border-t border-line bg-surface px-4 pt-3 pb-[max(0.75rem,env(safe-area-inset-bottom))] shadow-xl',
          className,
        )}
      >
        <div className="mx-auto max-w-3xl">{children}</div>
      </div>
    </>
  )
}
