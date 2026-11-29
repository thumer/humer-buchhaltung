import { DropdownMenu as Radix } from 'radix-ui'
import type { ReactNode } from 'react'
import { cx } from './cx.ts'

/** A menu that opens from a button. Arrow keys move, Enter chooses, Escape closes. */
export function Menu({
  trigger,
  label,
  align = 'start',
  triggerClassName,
  children,
}: {
  /** What the button shows. */
  trigger: ReactNode
  /** What the button is for, when its content alone does not say it. */
  label?: string
  align?: 'start' | 'end'
  triggerClassName?: string
  children: ReactNode
}) {
  return (
    <Radix.Root>
      <Radix.Trigger aria-label={label} className={triggerClassName}>
        {trigger}
      </Radix.Trigger>
      <Radix.Portal>
        <Radix.Content
          align={align}
          sideOffset={6}
          className="z-50 max-h-[var(--radix-dropdown-menu-content-available-height)] min-w-56 overflow-y-auto rounded-control border border-line bg-surface p-1.5 shadow-xl"
        >
          {children}
        </Radix.Content>
      </Radix.Portal>
    </Radix.Root>
  )
}

const item =
  'flex min-h-10 w-full cursor-pointer items-center gap-2.5 rounded-md px-2.5 py-2 text-left outline-none ' +
  'data-[highlighted]:bg-sunken data-[disabled]:cursor-not-allowed data-[disabled]:opacity-55'

export function MenuItem({ onSelect, children, className }: { onSelect: () => void; children: ReactNode; className?: string }) {
  return (
    <Radix.Item onSelect={onSelect} className={cx(item, className)}>
      {children}
    </Radix.Item>
  )
}

/** One of several choices of which exactly one is active. */
export function MenuChoice({
  checked,
  onSelect,
  children,
}: {
  checked: boolean
  onSelect: () => void
  children: ReactNode
}) {
  return (
    <Radix.CheckboxItem checked={checked} onSelect={onSelect} className={cx(item, checked && 'font-semibold')}>
      <span aria-hidden="true" className={cx('w-4 text-accent', !checked && 'invisible')}>
        ✓
      </span>
      {children}
    </Radix.CheckboxItem>
  )
}

export function MenuLabel({ children }: { children: ReactNode }) {
  return <Radix.Label className="px-2.5 pt-2 pb-1 text-sm text-ink-muted">{children}</Radix.Label>
}

export function MenuSeparator() {
  return <Radix.Separator className="my-1.5 h-px bg-line" />
}
