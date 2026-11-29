import { useEffect, useEffectEvent } from 'react'
import { cx } from './cx.ts'

/*
  Keys are written the same way for showing them (Kbd), binding them (useHotkey) and telling
  screen readers (keyShortcuts): modifiers and one key joined by "+", for example "Enter",
  "Escape", "j", "?", "ArrowDown", "Mod+Enter", "Shift+Delete". "Mod" is Ctrl, or ⌘ on Apple
  devices. Key names are those of KeyboardEvent.key; "Space" stands for the space bar.
*/

const apple = typeof navigator !== 'undefined' && /Mac|iPhone|iPad|iPod/.test(navigator.userAgent)

interface Combo {
  key: string
  ctrl: boolean
  alt: boolean
  shift: boolean
  meta: boolean
}

function parse(combo: string): Combo {
  const parts = combo.split('+')
  const key = parts.pop()
  if (!key) throw new Error(`Hotkey "${combo}" names no key.`)
  const parsed: Combo = { key: key === 'Space' ? ' ' : key, ctrl: false, alt: false, shift: false, meta: false }
  for (const modifier of parts) {
    switch (modifier) {
      case 'Mod':
        if (apple) parsed.meta = true
        else parsed.ctrl = true
        break
      case 'Ctrl':
        parsed.ctrl = true
        break
      case 'Alt':
        parsed.alt = true
        break
      case 'Shift':
        parsed.shift = true
        break
      case 'Meta':
        parsed.meta = true
        break
      default:
        throw new Error(`Hotkey "${combo}" has an unknown modifier "${modifier}".`)
    }
  }
  return parsed
}

function matches(combo: Combo, event: KeyboardEvent): boolean {
  if (event.ctrlKey !== combo.ctrl || event.altKey !== combo.alt || event.metaKey !== combo.meta) return false
  const letter = /^[a-z]$/i.test(combo.key)
  // For "?" or "/" Shift is part of typing the character on many layouts, so it does not count.
  if (combo.key.length === 1 && !letter) return event.key === combo.key
  if (event.shiftKey !== combo.shift) return false
  if (!letter) return event.key === combo.key
  // With Alt, some systems produce another character for a letter; the key's position still tells.
  return event.key.toLowerCase() === combo.key.toLowerCase() || (event.key.length !== 1 && event.code === `Key${combo.key.toUpperCase()}`)
}

/** Where the person is typing: plain keys belong to the field there. */
function isTyping(target: Element): boolean {
  if (target instanceof HTMLElement && target.isContentEditable) return true
  if (target instanceof HTMLTextAreaElement || target instanceof HTMLSelectElement) return true
  if (target instanceof HTMLInputElement) {
    return !['checkbox', 'radio', 'button', 'submit', 'reset', 'range', 'color', 'file', 'image'].includes(target.type)
  }
  // Open menus and lists jump to an entry by its first letter.
  return target.closest('[role="menu"], [role="listbox"]') !== null
}

/** Elements that do something themselves on Enter or Space. */
const activating =
  'button, a[href], summary, input, select, textarea, tr[tabindex], [contenteditable], ' +
  '[role="button"], [role="link"], [role="checkbox"], [role="radio"], [role="switch"], [role="tab"], ' +
  '[role="option"], [role="menuitem"], [role="menuitemcheckbox"], [role="menuitemradio"], [role="row"]'

export interface HotkeyOptions {
  /** false switches the key off, for example while nothing is there to act on. */
  enabled?: boolean
  /** Also fires while the person types in a field. Only for keys with Ctrl, Alt or ⌘ is that the default. */
  inFields?: boolean
  /** Fires while the focus is in a dialog. For keys that belong to the dialog. */
  inDialog?: boolean
  /** Fires again and again while the key is held, for moving through a list. */
  repeat?: boolean
}

/**
 * Binds one or several keys to an action while the component is mounted, such as Enter for
 * „Bestätigen“. The rules, so that a key never does something unexpected:
 *
 * - Modifiers must match exactly: "Enter" does not fire on Ctrl+Enter.
 * - Plain keys (without Ctrl, Alt or ⌘) do not fire while the person types in a text field,
 *   select, textarea or editable text, or moves through an open menu or list (`inFields`).
 * - Enter and Space without Ctrl, Alt or ⌘ do not fire while the focus is on something that
 *   handles them itself (button, link, checkbox, table row …), so that one key press never does
 *   two things. Combinations such as Mod+Enter fire there too: no element handles them.
 * - Nothing fires while the focus is in a dialog, unless the key belongs to it (`inDialog`).
 * - Holding a key fires once (`repeat`). Keys already handled elsewhere (`defaultPrevented`)
 *   and keys of an input method still composing a character are left alone.
 * - When the key fires, the browser's own reaction to it is prevented.
 *
 * Show the key next to its action with `Kbd` and tell screen readers with `keyShortcuts`.
 */
export function useHotkey(combo: string | readonly string[], onKey: (event: KeyboardEvent) => void, options: HotkeyOptions = {}) {
  const { enabled = true, inFields = false, inDialog = false, repeat = false } = options
  const fire = useEffectEvent(onKey)
  // A plain string, so that a new array with the same keys does not bind them anew.
  const combos = typeof combo === 'string' ? combo : combo.join(' ')

  useEffect(() => {
    if (!enabled) return
    const parsed = combos.split(' ').map(parse)

    function onKeyDown(event: KeyboardEvent) {
      if (event.defaultPrevented || event.isComposing || (event.repeat && !repeat)) return
      const combo = parsed.find((candidate) => matches(candidate, event))
      if (!combo) return
      const target = event.target instanceof Element ? event.target : null
      if (target && target !== document.body) {
        // Shift alone does not make a command: Shift+Enter still belongs to the field or button.
        const plain = !combo.ctrl && !combo.alt && !combo.meta
        if (plain && !inFields && isTyping(target)) return
        if (plain && (combo.key === 'Enter' || combo.key === ' ') && target.matches(activating)) return
        if (!inDialog && target.closest('[role="dialog"], [role="alertdialog"]')) return
      }
      event.preventDefault()
      fire(event)
    }

    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [combos, enabled, inFields, inDialog, repeat])
}

const keyNames: Record<string, string> = {
  Mod: apple ? '⌘' : 'Strg',
  Ctrl: 'Strg',
  Meta: apple ? '⌘' : 'Win',
  Alt: apple ? '⌥' : 'Alt',
  Shift: 'Umschalt',
  Enter: 'Enter',
  Escape: 'Esc',
  Space: 'Leertaste',
  Delete: 'Entf',
  Backspace: 'Rücktaste',
  Tab: 'Tab',
  ArrowUp: '↑',
  ArrowDown: '↓',
  ArrowLeft: '←',
  ArrowRight: '→',
  PageUp: 'Bild ↑',
  PageDown: 'Bild ↓',
}

/**
 * Shows a key or combination next to the action it triggers, for example „Bestätigen“ with
 * Enter. Hidden from screen readers and on touch screens; the action itself carries
 * `aria-keyshortcuts={keyShortcuts(combo)}`. Takes the colour of its surroundings, so it also
 * works inside the main button.
 */
export function Kbd({ combo, className }: { combo: string; className?: string }) {
  return (
    <span aria-hidden="true" className={cx('inline-flex items-center gap-1 pointer-coarse:hidden', className)}>
      {combo.split('+').map((key, index) => (
        <kbd
          key={index}
          className="inline-block min-w-[1.6em] rounded-[0.3125rem] border border-current/35 px-1.5 text-center font-sans text-[0.75rem] leading-[1.45rem] font-semibold"
        >
          {keyNames[key] ?? (key.length === 1 ? key.toUpperCase() : key)}
        </kbd>
      ))}
    </span>
  )
}

/** The combination as `aria-keyshortcuts` expects it: "Mod+Enter" → "Control+Enter". */
export function keyShortcuts(combo: string | readonly string[]): string {
  const combos = typeof combo === 'string' ? [combo] : combo
  return combos
    .map((single) => {
      const { key, ctrl, alt, shift, meta } = parse(single)
      return [ctrl && 'Control', alt && 'Alt', shift && 'Shift', meta && 'Meta', key === ' ' ? 'Space' : key].filter(Boolean).join('+')
    })
    .join(' ')
}
