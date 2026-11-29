import { Camera, FileText, FileUp } from 'lucide-react'
import { useId, useRef, useState, type DragEvent, type ReactNode } from 'react'
import { cx } from './cx.ts'
import { formatBytes } from './format.ts'

/** Whether a file fits an `accept` list such as "application/pdf,image/*,.xml". */
function accepts(file: File, accept: string): boolean {
  const patterns = accept
    .split(',')
    .map((pattern) => pattern.trim().toLowerCase())
    .filter(Boolean)
  if (patterns.length === 0) return true
  const name = file.name.toLowerCase()
  const type = file.type.toLowerCase()
  return patterns.some((pattern) =>
    pattern.startsWith('.') ? name.endsWith(pattern) : pattern.endsWith('/*') ? type.startsWith(pattern.slice(0, -1)) : type === pattern,
  )
}

/**
 * Choose files, or drop them onto the area. Reports what was chosen through `onFiles` and
 * shows only its own state: dragging over, and the names of the files chosen last. Uploading
 * is up to the page; to empty the picker afterwards, give it a new `key`. With `capture` a
 * phone opens the camera straight away, and a link below offers a file that is already on it.
 */
export function FilePicker({
  label,
  hint,
  error,
  prompt,
  accept = 'application/pdf,image/*',
  acceptText = 'PDF oder Bild',
  multiple,
  capture,
  disabled,
  onFiles,
  id,
}: {
  label: string
  hint?: ReactNode
  error?: string
  /** The text in the area; by default „Datei wählen“, or „Foto aufnehmen“ on a phone with `capture`. */
  prompt?: string
  accept?: string
  /** `accept` in words, for the message about files that were left out. */
  acceptText?: string
  multiple?: boolean
  /** Which camera a phone opens: the one on the back (`environment`) suits receipts. */
  capture?: 'environment' | 'user'
  disabled?: boolean
  onFiles: (files: File[]) => void
  id?: string
}) {
  const generated = useId()
  const inputId = id ?? generated
  const [dragging, setDragging] = useState(false)
  const [chosen, setChosen] = useState<File[]>([])
  const [skipped, setSkipped] = useState(0)
  // dragenter and dragleave also fire for every element inside the area; only the count tells when the pointer left it.
  const depth = useRef(0)

  function take(list: FileList | null) {
    const all = Array.from(list ?? [])
    const fitting = all.filter((file) => accepts(file, accept))
    const files = multiple ? fitting : fitting.slice(0, 1)
    setSkipped(all.length - files.length)
    if (files.length === 0) return
    setChosen(files)
    onFiles(files)
  }

  function onDrag(event: DragEvent<HTMLLabelElement>, change: 1 | -1 | 0) {
    if (disabled || !event.dataTransfer.types.includes('Files')) return
    event.preventDefault()
    depth.current = Math.max(0, depth.current + change)
    setDragging(depth.current > 0)
  }

  const describedBy = [`${inputId}-files`, error ? `${inputId}-error` : hint ? `${inputId}-hint` : null].filter(Boolean).join(' ')

  return (
    <div className="grid gap-1.5">
      <span id={`${inputId}-label`} className="text-[0.9375rem] font-semibold">
        {label}
      </span>
      <label
        htmlFor={inputId}
        onDragEnter={(event) => onDrag(event, 1)}
        onDragLeave={(event) => onDrag(event, -1)}
        onDragOver={(event) => onDrag(event, 0)}
        onDrop={(event) => {
          if (disabled) return
          event.preventDefault()
          depth.current = 0
          setDragging(false)
          take(event.dataTransfer.files)
        }}
        className={cx(
          'flex min-h-32 flex-col items-center justify-center gap-1 rounded-card border-2 border-dashed px-5 py-6 text-center transition-colors',
          'has-[:focus-visible]:outline-2 has-[:focus-visible]:outline-offset-2 has-[:focus-visible]:outline-focus',
          dragging ? 'border-accent bg-accent-soft' : error ? 'border-danger bg-surface' : 'border-line-strong bg-surface',
          disabled ? 'cursor-not-allowed opacity-55' : 'cursor-pointer hover:border-accent',
        )}
      >
        <input
          id={inputId}
          type="file"
          className="sr-only"
          accept={accept}
          multiple={multiple}
          capture={capture}
          disabled={disabled}
          aria-labelledby={`${inputId}-label`}
          aria-describedby={describedBy}
          aria-invalid={error ? true : undefined}
          onChange={(event) => {
            take(event.target.files)
            // Otherwise choosing the same file again would not be noticed.
            event.target.value = ''
          }}
        />
        {capture ? <Camera aria-hidden="true" className="size-7 text-accent" /> : <FileUp aria-hidden="true" className="size-7 text-accent" />}
        {prompt ? (
          <span className="font-semibold text-accent">{prompt}</span>
        ) : capture ? (
          <>
            <span className="hidden font-semibold text-accent pointer-coarse:inline">Foto aufnehmen</span>
            <span className="font-semibold text-accent pointer-coarse:hidden">{multiple ? 'Dateien wählen' : 'Datei wählen'}</span>
          </>
        ) : (
          <span className="font-semibold text-accent">{multiple ? 'Dateien wählen' : 'Datei wählen'}</span>
        )}
        <span className="text-sm text-ink-muted pointer-coarse:hidden">{dragging ? 'Zum Übernehmen loslassen' : 'oder hierher ziehen'}</span>
      </label>

      {capture ? (
        // The camera opens at once on a phone; a file already on it (a PDF from the mail, an older photo) is chosen here.
        <label
          htmlFor={`${inputId}-vorhanden`}
          className={cx(
            'hidden justify-self-start rounded py-1 text-accent underline underline-offset-[3px] pointer-coarse:inline-block',
            'has-[:focus-visible]:outline-2 has-[:focus-visible]:outline-offset-2 has-[:focus-visible]:outline-focus',
            disabled ? 'cursor-not-allowed opacity-55' : 'cursor-pointer',
          )}
        >
          {multiple ? 'Oder vorhandene Dateien wählen' : 'Oder eine vorhandene Datei wählen'}
          <input
            id={`${inputId}-vorhanden`}
            type="file"
            className="sr-only"
            accept={accept}
            multiple={multiple}
            disabled={disabled}
            aria-describedby={describedBy}
            onChange={(event) => {
              take(event.target.files)
              event.target.value = ''
            }}
          />
        </label>
      ) : null}

      <div id={`${inputId}-files`} aria-live="polite">
        {chosen.length > 0 ? (
          <ul className="grid gap-1 text-sm">
            {chosen.map((file, index) => (
              <li key={`${file.name}-${index}`} className="flex min-w-0 items-center gap-2">
                <FileText aria-hidden="true" className="size-4 shrink-0 text-ink-muted" />
                <span className="min-w-0 truncate">{file.name}</span>
                <span className="shrink-0 text-ink-muted tabular-nums">{formatBytes(file.size)}</span>
              </li>
            ))}
          </ul>
        ) : null}
        {skipped > 0 ? (
          <p className="text-sm text-ink-muted">
            {skipped === 1 ? 'Eine Datei wurde' : `${skipped} Dateien wurden`} übergangen: {multiple ? acceptText : `nur eine Datei, ${acceptText}`}.
          </p>
        ) : null}
      </div>

      {error ? (
        <p id={`${inputId}-error`} className="text-sm text-danger" role="alert">
          {error}
        </p>
      ) : hint ? (
        <p id={`${inputId}-hint`} className="text-sm text-ink-muted">
          {hint}
        </p>
      ) : null}
    </div>
  )
}
