import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { Controller, useForm } from 'react-hook-form'
import { z } from 'zod'
import { BottomBar } from '../ui/BottomBar.tsx'
import { Button, buttonLook, TextButton } from '../ui/Button.tsx'
import { ChatBubble, chipLook, Thinking } from '../ui/Chat.tsx'
import { ChoiceCards } from '../ui/ChoiceCards.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Disclosure } from '../ui/Disclosure.tsx'
import { Badge, EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { CheckField, DateField, FieldGroup, MoneyField, PasswordField, PercentField, SelectField, SuggestField, TextAreaField, TextField, type Suggestion } from '../ui/Field.tsx'
import { FigureList, Progress, Stat } from '../ui/Figures.tsx'
import { FilePicker } from '../ui/FilePicker.tsx'
import { FullScreen } from '../ui/FullScreen.tsx'
import { formatDate, formatEuro } from '../ui/format.ts'
import { Kbd, keyShortcuts, useHotkey } from '../ui/Keyboard.tsx'
import { Amount, Card, PageHeader, Row, RowButton, RowList, RowTitle, Section, SplitView, Toolbar } from '../ui/Layout.tsx'
import { Menu, MenuChoice, MenuItem, MenuLabel, MenuSeparator } from '../ui/Menu.tsx'
import { Segmented } from '../ui/Segmented.tsx'
import { DataTable, type Column } from '../ui/Table.tsx'
import { useToast } from '../ui/Toast.tsx'

// Fictitious rows, only to show what a table looks like.
interface SampleRow {
  id: string
  date: string
  partner: string
  text: string
  net: number
  tax: number
}

const sampleRows: SampleRow[] = [
  { id: '1', date: '2026-10-05', partner: 'Abnehmer Muster', text: 'Einspeisung September', net: 612.4, tax: 0 },
  { id: '2', date: '2026-10-12', partner: 'Netzbetreiber Beispiel', text: 'Netzkosten Oktober', net: -14, tax: -2.8 },
  { id: '3', date: '2026-10-20', partner: 'Elektro Probe', text: 'Ersatzteil Wechselrichter', net: -1234.56, tax: -246.91 },
]

const sum = (rows: SampleRow[], pick: (row: SampleRow) => number) => rows.reduce((total, row) => total + pick(row), 0)

const sampleColumns: Column<SampleRow>[] = [
  { key: 'date', header: 'Datum', cell: (row) => formatDate(row.date), footer: 'Summe' },
  { key: 'partner', header: 'Partner', cell: (row) => row.partner },
  { key: 'text', header: 'Text', cell: (row) => row.text, hideOnPhone: true },
  { key: 'net', header: 'Netto', align: 'right', cell: (row) => <Amount value={row.net} />, footer: <Amount value={sum(sampleRows, (row) => row.net)} /> },
  { key: 'tax', header: 'USt', align: 'right', hideOnPhone: true, cell: (row) => <Amount value={row.tax} />, footer: <Amount value={sum(sampleRows, (row) => row.tax)} /> },
]

// A longer fictitious list for filtering, ticking and sums.
const listRows: SampleRow[] = [
  ...sampleRows,
  { id: '4', date: '2026-11-03', partner: 'Abnehmer Muster', text: 'Einspeisung Oktober', net: 587.1, tax: 0 },
  { id: '5', date: '2026-11-07', partner: 'Versicherung Exempel', text: 'Anlagenversicherung', net: -96, tax: 0 },
  { id: '6', date: '2026-11-14', partner: 'Netzbetreiber Beispiel', text: 'Netzkosten November', net: -14, tax: -2.8 },
  { id: '7', date: '2026-11-21', partner: 'Bürobedarf Muster', text: 'Ordner und Papier', net: -23.25, tax: -4.65 },
]

const columnsFor = (rows: SampleRow[]): Column<SampleRow>[] => [
  { key: 'date', header: 'Datum', cell: (row) => formatDate(row.date), footer: 'Summe' },
  { key: 'text', header: 'Text', cell: (row) => <RowTitle title={row.text} sub={row.partner} /> },
  { key: 'tax', header: 'USt', align: 'right', hideOnPhone: true, cell: (row) => <Amount value={row.tax} />, footer: <Amount value={sum(rows, (row) => row.tax)} /> },
  { key: 'net', header: 'Netto', align: 'right', cell: (row) => <Amount value={row.net} />, footer: <Amount value={sum(rows, (row) => row.net)} /> },
]

// Sortable by date and by size of the amount; rows without tax are drawn quiet.
const sortableColumns: Column<SampleRow>[] = [
  { key: 'date', header: 'Datum', cell: (row) => formatDate(row.date), compare: (a, b) => a.date.localeCompare(b.date) },
  { key: 'text', header: 'Text', cell: (row) => <RowTitle title={row.text} sub={row.partner} /> },
  { key: 'net', header: 'Netto', align: 'right', cell: (row) => <Amount value={row.net} />, compare: (a, b) => Math.abs(a.net) - Math.abs(b.net), firstDescending: true },
]

type Direction = 'alle' | 'einnahmen' | 'ausgaben'

const partners: Suggestion[] = [
  { id: 'p1', text: 'Abnehmer Muster', detail: 'Zuletzt: Einspeisung, 0 %' },
  { id: 'p2', text: 'Netzbetreiber Beispiel', detail: 'Zuletzt: Netzkosten, 20 %' },
  { id: 'p3', text: 'Elektro Probe', detail: 'Zuletzt: Ersatzteil, 20 %' },
  { id: 'p4', text: 'Versicherung Exempel', detail: 'Zuletzt: Versicherung, 0 %' },
  { id: 'p5', text: 'Bürobedarf Muster', detail: 'Zuletzt: Büromaterial, 20 %' },
  { id: 'p6', text: 'Telefonanbieter Beispiel', detail: 'Zuletzt: Telefon, 20 %' },
]

// Prepared items, as the Eingang would offer them.
const inboxItems = [
  { id: 'e1', text: 'Netzkosten Dezember', partner: 'Netzbetreiber Beispiel', amount: -16.8 },
  { id: 'e2', text: 'Einspeisung November', partner: 'Abnehmer Muster', amount: 541.3 },
  { id: 'e3', text: 'Wartung Wechselrichter', partner: 'Elektro Probe', amount: -240 },
]

const buchungSchema = z.object({
  partner: z.string().trim().min(1, 'Bitte einen Partner angeben.'),
  datum: z.string().min(1, 'Bitte das Datum des Belegs angeben.'),
  betrag: z
    .number()
    .nullable()
    .refine((value) => value !== null && value !== 0, 'Bitte den Betrag laut Beleg eingeben.'),
  steuersatz: z.number().nullable(),
})

type BuchungForm = z.infer<typeof buchungSchema>

const buchungDefaults: BuchungForm = { partner: '', datum: '2026-11-29', betrag: null, steuersatz: 20 }

const swatches = [
  ['canvas', 'bg-canvas'],
  ['surface', 'bg-surface'],
  ['sunken', 'bg-sunken'],
  ['accent', 'bg-accent'],
  ['accent-soft', 'bg-accent-soft'],
  ['danger', 'bg-danger'],
  ['danger-soft', 'bg-danger-soft'],
  ['warning-soft', 'bg-warning-soft'],
  ['line-strong', 'bg-line-strong'],
] as const

/** Shows every building block of the interface in one place, in the current light or dark mode. */
export function GalleryPage() {
  const toast = useToast()
  const [dialog, setDialog] = useState(false)
  const [fullScreen, setFullScreen] = useState<'default' | 'camera' | null>(null)
  const [dense, setDense] = useState(false)
  const [choice, setChoice] = useState('eins')
  const [opened, setOpened] = useState<string | null>(null)

  const [quarter, setQuarter] = useState<'Q1' | 'Q2' | 'Q3' | 'Q4'>('Q3')
  const [view, setView] = useState<'offen' | 'erledigt'>('offen')
  const [choiceCard, setChoiceCard] = useState<'mappe' | 'excel' | 'pdf' | 'datev'>('mappe')
  const [paid, setPaid] = useState<'bank' | 'bar'>('bank')
  const [amount, setAmount] = useState<number | null>(null)
  const [share, setShare] = useState<number | null>(20)
  const [partner, setPartner] = useState('')
  const [picked, setPicked] = useState<Suggestion | null>(null)

  const [direction, setDirection] = useState<Direction>('alle')
  const [search, setSearch] = useState('')
  const [selected, setSelected] = useState<Set<string>>(new Set())
  const [confirmed, setConfirmed] = useState<Set<string>>(new Set())
  const [current, setCurrent] = useState<string | undefined>('3')
  const [sumDialog, setSumDialog] = useState<'einnahmen' | 'ausgaben' | null>(null)

  const [inbox, setInbox] = useState(inboxItems)
  const [hotkeysOn, setHotkeysOn] = useState(true)
  const [files, setFiles] = useState<string | null>(null)
  const [bottomBar, setBottomBar] = useState(false)
  const [disclosureOpen, setDisclosureOpen] = useState(false)

  const filtered = listRows.filter(
    (row) =>
      !confirmed.has(row.id) &&
      (direction === 'alle' || (direction === 'einnahmen' ? row.net > 0 : row.net < 0)) &&
      `${row.text} ${row.partner}`.toLocaleLowerCase('de-AT').includes(search.trim().toLocaleLowerCase('de-AT')),
  )
  const income = listRows.filter((row) => row.net > 0)
  const expenses = listRows.filter((row) => row.net < 0)
  const selectedShown = filtered.filter((row) => selected.has(row.id))

  const form = useForm<BuchungForm>({ resolver: zodResolver(buchungSchema), defaultValues: buchungDefaults })

  function confirm(item: (typeof inboxItems)[number]) {
    setInbox((items) => items.filter((entry) => entry.id !== item.id))
    toast({
      text: `„${item.text}“ bestätigt.`,
      // Back to where it was, between the items that are still open.
      undo: () => setInbox((items) => inboxItems.filter((entry) => entry.id === item.id || items.some((open) => open.id === entry.id))),
    })
  }

  const firstOpen = inbox[0]
  useHotkey('Enter', () => firstOpen && confirm(firstOpen), { enabled: hotkeysOn && firstOpen !== undefined })

  return (
    <>
      <PageHeader
        title="Bausteine der Oberfläche"
        lead="Alle Elemente, aus denen die Seiten gebaut sind. Hell oder dunkel lässt sich im Menü rechts oben umschalten."
        actions={<Button variant="primary">Hauptaktion</Button>}
      />

      <Section title="Farben" lead="Eine Akzentfarbe; Rot nur für Fehler und Endgültiges, Gelb für Hinweise.">
        <ul className="grid grid-cols-3 gap-3 sm:grid-cols-5">
          {swatches.map(([name, className]) => (
            <li key={name} className="text-sm">
              <span className={`block h-12 rounded-control border border-line ${className}`} />
              <span className="mt-1 block text-ink-muted">{name}</span>
            </li>
          ))}
        </ul>
      </Section>

      <Section title="Schrift">
        <Card className="grid gap-3 px-5 py-5">
          <h1>Überschrift einer Seite</h1>
          <h2>Überschrift eines Abschnitts</h2>
          <h3>Überschrift einer Gruppe</h3>
          <p>
            Fließtext in normaler Größe. <a href="#schrift">Ein Verweis</a> im Text und <code>eine Kennung</code>.
          </p>
          <p className="text-ink-muted">Erklärender Text in gedämpfter Farbe.</p>
          <p className="text-sm text-ink-muted">Kleiner Text für Hinweise unter Feldern.</p>
        </Card>
      </Section>

      <Section title="Beträge" lead="Rechtsbündig, Ziffern gleich breit, österreichisches Format. Der eine wichtige Betrag einer Ansicht steht groß.">
        <Card className="grid gap-4 px-5 py-5 sm:grid-cols-2">
          <div>
            <p className="text-ink-muted">Guthaben im Quartal</p>
            <Amount value={1234.5} emphasis />
          </div>
          <div className="grid justify-items-end gap-1">
            <Amount value={612.4} />
            <Amount value={-14} />
            <Amount value={-1234.56} />
          </div>
        </Card>
      </Section>

      <Section
        title="Kennzahlen"
        lead="Eine Zahl mit Beschriftung, groß und ruhig. Lässt sie sich öffnen, zeigt ein Pfeil das an; dahinter stehen die Einzelposten."
      >
        <div className="grid gap-3 sm:grid-cols-3">
          <Stat label="Offen im Eingang" value={7} sub="davon 2 seit über einer Woche" tone="warning" onOpen={() => setOpened('Eingang')} />
          <Stat label="Zahllast 3. Quartal" amount={1234.5} sub="fällig am 15.11.2026" onOpen={() => setSumDialog('ausgaben')} />
          <Stat label="Gutschrift 2. Quartal" amount={86.4} tone="accent" sub="Gemeldet am 14.08.2026" />
        </div>
        <div className="mt-4 grid gap-3 sm:grid-cols-3">
          <Stat size="sm" label="Einnahmen netto" amount={1199.5} sub="2 Buchungen" onOpen={() => setSumDialog('einnahmen')} />
          <Stat size="sm" label="Ausgaben netto" amount={-1381.81} sub="5 Buchungen" onOpen={() => setSumDialog('ausgaben')} />
          <Stat size="sm" label="Differenz netto" amount={-182.31} sub="Klein: am Handy stehen Beschriftung und Zahl in einer Zeile." />
        </div>
        <Stat className="mt-4" size="lg" label="Zahllast" amount={1234.5} sub="Groß: das eine Ergebnis, um das es in einer Ansicht geht." />
        <Card className="mt-4 grid gap-6 px-5 py-5 sm:grid-cols-2">
          <Progress label="Stand des Quartals" value={9} max={12} valueText="9 von 12 erwarteten Vorgängen" />
          <Progress label="Belege geprüft" value={12} max={12} valueText="Alle 12 geprüft" />
        </Card>
      </Section>

      <Section title="Aufstellung" lead="Wenige Beträge, die zu einem Ergebnis führen, wie auf einem Kassenzettel. Jede Zahl kommt vom Server; die Liste rechnet nichts.">
        <FigureList
          label="Mobiliar 2025"
          items={[
            { label: 'Ausgaben des Jahres', figure: 489 },
            { label: 'Vortrag aus Vorjahren', figure: 0, hint: 'kein Vortrag aus Vorjahren' },
            { label: 'Voraussetzung', figure: 'erfüllt', hint: 'Genug Telearbeitstage laut Lohnzettel.' },
            { label: 'Abgezogen', figure: 300, hint: 'Höchstens 300,00 € im Jahr.', result: true },
            { label: 'Vortrag ins Folgejahr', figure: 189 },
          ]}
        />
      </Section>

      <Section title="Knöpfe">
        <div className="flex flex-wrap items-center gap-3">
          <Button variant="primary">Speichern</Button>
          <Button>Abbrechen</Button>
          <Button variant="ghost">Nebensache</Button>
          <Button variant="danger">Deaktivieren</Button>
          <Button variant="primary" disabled>
            Nicht möglich
          </Button>
          <Button size="sm">Klein</Button>
          <TextButton>Aktion als Verweis</TextButton>
        </div>
        <p className="mt-4 max-w-prose text-sm text-ink-muted">Ein Verweis, der wie ein Knopf aussieht, führt woandershin, etwa zum nächsten Schritt oder zu einer Datei:</p>
        <div className="mt-2 flex flex-wrap items-center gap-3">
          <a href="#knoepfe" className={buttonLook({ variant: 'primary' })}>
            Beleg aufnehmen
          </a>
          <a href="#knoepfe" className={buttonLook()}>
            In neuem Tab öffnen
          </a>
          <a href="#knoepfe" className={buttonLook({ size: 'sm' })}>
            Herunterladen
          </a>
        </div>
      </Section>

      <Section title="Auswahl in einer Zeile" lead="Zwei bis fünf Möglichkeiten nebeneinander. Die Pfeiltasten wechseln die Auswahl; am Handy füllt die Zeile die Breite.">
        <Card className="grid gap-5 px-5 py-5">
          <Segmented
            label="Buchungen"
            value={direction}
            onValueChange={setDirection}
            options={[
              { value: 'alle', label: 'Alle', count: listRows.length },
              { value: 'einnahmen', label: 'Einnahmen', count: income.length },
              { value: 'ausgaben', label: 'Ausgaben', count: expenses.length },
            ]}
          />
          <Segmented
            label="Quartal"
            value={quarter}
            onValueChange={setQuarter}
            options={[
              { value: 'Q1', label: 'Q1' },
              { value: 'Q2', label: 'Q2' },
              { value: 'Q3', label: 'Q3' },
              { value: 'Q4', label: 'Q4', disabled: true },
            ]}
          />
          <Segmented
            label="Bezahlt"
            hint={paid === 'bank' ? 'Vom Betriebskonto überwiesen oder abgebucht.' : 'Bar aus der Kassa des Betriebs bezahlt.'}
            value={paid}
            onValueChange={setPaid}
            options={[
              { value: 'bank', label: 'Bank' },
              { value: 'bar', label: 'Bar' },
            ]}
          />
          <Segmented
            label="Gesperrt"
            value={view}
            onValueChange={setView}
            disabled
            options={[
              { value: 'offen', label: 'Offen' },
              { value: 'erledigt', label: 'Erledigt' },
            ]}
          />
        </Card>
      </Section>

      <Section
        title="Auswahl als Karten"
        lead="Wenige Möglichkeiten, die je einen Satz Erklärung brauchen. Die ganze Karte ist anklickbar; Tab erreicht die gewählte, die Pfeiltasten wechseln."
      >
        <Card className="grid gap-5 px-5 py-5">
          <ChoiceCards
            legend="Was soll exportiert werden?"
            value={choiceCard}
            onChange={setChoiceCard}
            options={[
              { value: 'mappe', title: 'Jahresmappe (ZIP)', description: 'Alles zusammen: Auswertungen, Belege nach Quartal und ein Belegverzeichnis.' },
              { value: 'excel', title: 'Excel-Arbeitsmappe', description: 'Im Aufbau der bisherigen Mappen.' },
              { value: 'pdf', title: 'Einzelne Auswertung (PDF)' },
              { value: 'datev', title: 'DATEV-Format', description: 'Nicht eingerichtet.', disabled: true },
            ]}
          />
          <ChoiceCards
            legend="Gesperrt"
            hint="Während eine Datei geladen wird, bleibt die Wahl stehen."
            value="mappe"
            disabled
            onChange={() => undefined}
            options={[
              { value: 'mappe', title: 'Jahresmappe (ZIP)' },
              { value: 'excel', title: 'Excel-Arbeitsmappe' },
            ]}
          />
        </Card>
      </Section>

      <Section title="Formular">
        <Card className="grid gap-4 px-5 py-5 sm:grid-cols-2">
          <TextField label="Bezeichnung" placeholder="z. B. Hausbank" hint="Ein Hinweis erklärt, wofür das Feld da ist." />
          <TextField label="IBAN" defaultValue="AT00 falsch" error="Das ist keine gültige IBAN. Bitte Ziffern prüfen." />
          <SelectField label="Art" defaultValue="">
            <option value="" disabled>
              Bitte wählen
            </option>
            <option>Personengemeinschaft</option>
            <option>Einzelunternehmen</option>
          </SelectField>
          <PasswordField label="Passwort" autoComplete="off" />
          <TextAreaField label="Notiz" className="sm:col-span-2" />
          <FieldGroup legend="Mehrere Möglichkeiten" hint="Alle Zugeordneten haben dieselben Rechte.">
            <CheckField label="Anna Muster" hint="anna.muster@example.invalid" defaultChecked />
            <CheckField label="Bernd Beispiel" hint="bernd.beispiel@example.invalid" />
            <CheckField label="Nicht wählbar" disabled />
          </FieldGroup>
        </Card>
      </Section>

      <Section
        title="Beträge, Sätze, Daten, Partner"
        lead="Beträge nehmen 1234,5 ebenso wie 1.234,50 oder -12 und zeigen nach dem Verlassen 1.234,50. Der Partner schlägt beim Tippen vor; Pfeil nach unten und Enter übernehmen."
      >
        <Card className="grid gap-4 px-5 py-5 sm:grid-cols-2">
          <MoneyField label="Betrag laut Beleg" value={amount} onValueChange={setAmount} hint={amount === null ? 'Brutto, wie auf dem Beleg.' : `Gelesen als ${formatEuro(amount)}.`} />
          <PercentField label="Privatanteil" value={share} onValueChange={setShare} hint="Anteil, der privat genutzt wird." />
          <MoneyField label="Netto" value={-1234.5} onValueChange={() => undefined} error="Der Betrag passt nicht zur Summe der Positionen. Bitte prüfen." />
          <MoneyField label="Umsatzsteuer" value={246.91} onValueChange={() => undefined} disabled hint="Wird aus Netto und Satz gerechnet." />
          <SuggestField
            label="Partner"
            value={partner}
            onValueChange={(text) => {
              setPartner(text)
              setPicked(null)
            }}
            suggestions={partners}
            onPick={setPicked}
            placeholder="Name eintippen"
            hint={picked ? `Übernommen: ${picked.text} (${picked.detail})` : 'Ein neuer Name ist ebenso möglich.'}
          />
          <DateField label="Belegdatum" defaultValue="2026-11-29" />
          <DateField label="Leistungsdatum" error="Bitte das Datum der Leistung angeben." />
          <DateField label="Gemeldet am" defaultValue="2026-10-15" disabled />
        </Card>
      </Section>

      <Section title="Formular mit React Hook Form" lead="Beträge und Partner laufen über Controller, Daten über register. Speichern meldet sich unten mit „Rückgängig“.">
        <Card className="px-5 py-5">
          <form
            noValidate
            onSubmit={(event) =>
              void form.handleSubmit((values) => {
                form.reset(buchungDefaults)
                toast({
                  text: `${values.partner}: ${formatEuro(values.betrag ?? 0)} vorgemerkt.`,
                  undo: () => form.reset(values),
                })
              })(event)
            }
          >
            <div className="grid gap-4 sm:grid-cols-2">
              <Controller
                control={form.control}
                name="partner"
                render={({ field, fieldState }) => (
                  <SuggestField
                    label="Partner"
                    suggestions={partners}
                    value={field.value}
                    onValueChange={field.onChange}
                    onBlur={field.onBlur}
                    ref={field.ref}
                    error={fieldState.error?.message}
                  />
                )}
              />
              <DateField label="Belegdatum" error={form.formState.errors.datum?.message} {...form.register('datum')} />
              <Controller
                control={form.control}
                name="betrag"
                render={({ field, fieldState }) => (
                  <MoneyField label="Betrag brutto" value={field.value} onValueChange={field.onChange} onBlur={field.onBlur} ref={field.ref} error={fieldState.error?.message} />
                )}
              />
              <Controller
                control={form.control}
                name="steuersatz"
                render={({ field, fieldState }) => (
                  <PercentField label="Steuersatz" value={field.value} onValueChange={field.onChange} onBlur={field.onBlur} ref={field.ref} error={fieldState.error?.message} />
                )}
              />
            </div>
            <DialogActions>
              <Button type="submit" variant="primary">
                Vormerken
              </Button>
            </DialogActions>
          </form>
        </Card>
      </Section>

      <Section title="Aufklappen" lead="Was selten gebraucht wird, bleibt zu; zugeklappt sagt eine Zeile, was darin steht oder was gilt.">
        <Card className="px-5 py-5">
          <Disclosure
            label="Leistungs- und Zahlungsdatum"
            summary="Leistung: wie Belegdatum · Zahlung: nicht angegeben"
            open={disclosureOpen}
            onOpenChange={setDisclosureOpen}
          >
            <div className="grid gap-4 sm:grid-cols-2">
              <DateField label="Leistungsdatum" hint="Leer: Es gilt das Belegdatum." />
              <DateField label="Zahlungsdatum" hint="Leer, solange offen." />
            </div>
          </Disclosure>
        </Card>
      </Section>

      <Section title="Hinweise">
        <div className="grid gap-3">
          <Notice kind="success">Änderungen gespeichert.</Notice>
          <Notice kind="warning">Der Zugang ist angelegt, aber die Einladung konnte nicht gesendet werden.</Notice>
          <Notice kind="error">Das hat nicht funktioniert. Bitte die Verbindung prüfen und erneut versuchen.</Notice>
          <Notice>Ein neutraler Hinweis.</Notice>
          <Notice kind="warning">
            <ul className="grid list-disc gap-1 pl-5">
              <li>Das Rechnungsdatum war schwer zu lesen.</li>
              <li>Der Steuersatz steht nicht auf dem Beleg.</li>
            </ul>
          </Notice>
          <div className="flex flex-wrap gap-2">
            <Badge tone="accent">Administrator</Badge>
            <Badge tone="warning">Eingeladen</Badge>
            <Badge tone="danger">Gesperrt bis 14:30</Badge>
            <Badge>Deaktiviert</Badge>
          </div>
          <Loading>Daten werden geladen …</Loading>
        </div>
      </Section>

      <Section
        title="Tabelle"
        lead="Ruhig als Standard, dicht für lange Listen. Eine Zeile öffnet sich mit Klick oder Enter, die Pfeiltasten wechseln die Zeile."
        actions={<Button onClick={() => setDense((current) => !current)}>{dense ? 'Ruhig anzeigen' : 'Dicht anzeigen'}</Button>}
      >
        <DataTable caption="Beispielbuchungen" columns={sampleColumns} rows={sampleRows} rowKey={(row) => row.id} dense={dense} onOpen={(row) => setOpened(row.text)} />
        {opened ? <p className="mt-2 text-sm text-ink-muted">Geöffnet: {opened}</p> : null}
      </Section>

      <Section
        title="Sortieren und leise Zeilen"
        lead="Spalten mit Sortierung tragen einen Pfeil; ein Klick oder Enter sortiert, ein zweiter dreht die Richtung. Erledigtes bleibt in der Liste, aber leise."
      >
        <DataTable
          caption="Beispielbuchungen, sortierbar"
          columns={sortableColumns}
          rows={listRows}
          rowKey={(row) => row.id}
          dense
          rowTone={(row) => (row.tax === 0 ? 'quiet' : undefined)}
        />
      </Section>

      <Section
        title="Liste mit Filter und Auswahl"
        lead="Summen öffnen ihre Einzelposten. Leertaste kreuzt die Zeile mit dem Fokus an, Umschalt mit Klick einen Bereich; die geöffnete Zeile ist markiert."
      >
        <div className="grid gap-4">
          <div className="grid gap-3 sm:grid-cols-2">
            <Stat size="sm" label="Einnahmen" amount={sum(income, (row) => row.net)} sub={`${income.length} Buchungen`} onOpen={() => setSumDialog('einnahmen')} />
            <Stat size="sm" label="Ausgaben" amount={sum(expenses, (row) => row.net)} sub={`${expenses.length} Buchungen`} onOpen={() => setSumDialog('ausgaben')} />
          </div>
          <Toolbar
            label="Filter"
            end={
              <Button
                variant="primary"
                disabled={selectedShown.length === 0}
                onClick={() => {
                  const ids = selectedShown.map((row) => row.id)
                  const before = confirmed
                  setConfirmed(new Set([...confirmed, ...ids]))
                  setSelected(new Set())
                  toast({
                    text: ids.length === 1 ? 'Eine Buchung bestätigt.' : `${ids.length} Buchungen bestätigt.`,
                    undo: () => {
                      setConfirmed(before)
                      setSelected(new Set(ids))
                    },
                  })
                }}
              >
                {selectedShown.length > 0 ? `${selectedShown.length} bestätigen` : 'Bestätigen'}
              </Button>
            }
          >
            <Segmented
              label="Art"
              value={direction}
              onValueChange={setDirection}
              options={[
                { value: 'alle', label: 'Alle' },
                { value: 'einnahmen', label: 'Einnahmen' },
                { value: 'ausgaben', label: 'Ausgaben' },
              ]}
            />
            <TextField label="Suche" type="search" value={search} onChange={(event) => setSearch(event.target.value)} placeholder="Text oder Partner" />
          </Toolbar>
          <DataTable
            caption="Buchungen mit Auswahl"
            dense
            columns={columnsFor(filtered)}
            rows={filtered}
            rowKey={(row) => row.id}
            selection={{ selected, onSelectedChange: setSelected, rowLabel: (row) => row.text }}
            current={current}
            onOpen={(row) => setCurrent(row.id)}
            empty={search ? `Nichts gefunden für „${search}“.` : 'Keine Buchungen in diesem Zeitraum.'}
          />
        </div>
      </Section>

      <Section
        title="Rückgängig statt Nachfrage"
        lead="Was sich zurücknehmen lässt, geschieht sofort und meldet sich unten mit „Rückgängig“. Enter bestätigt hier den ersten Vorschlag, außer der Fokus steht in einem Feld oder auf einem Knopf."
        actions={
          <Button variant="primary" disabled={!firstOpen} aria-keyshortcuts={keyShortcuts('Enter')} onClick={() => firstOpen && confirm(firstOpen)}>
            Ersten bestätigen <Kbd combo="Enter" />
          </Button>
        }
      >
        <div className="grid gap-4">
          {inbox.length > 0 ? (
            <RowList>
              {inbox.map((item) => (
                <Row key={item.id}>
                  <RowTitle title={item.text} sub={item.partner} />
                  <span className="flex items-center gap-4">
                    <Amount value={item.amount} />
                    <Button size="sm" onClick={() => confirm(item)}>
                      Bestätigen
                    </Button>
                  </span>
                </Row>
              ))}
            </RowList>
          ) : (
            <EmptyState title="Alles bestätigt" action={<Button onClick={() => setInbox(inboxItems)}>Beispiele wiederherstellen</Button>}>
              Jede Bestätigung ließ sich in der Meldung unten zurücknehmen.
            </EmptyState>
          )}
          <CheckField label="Tastenkürzel auf dieser Seite aktiv" checked={hotkeysOn} onChange={(event) => setHotkeysOn(event.target.checked)} />
          <div className="flex flex-wrap items-center gap-x-6 gap-y-2 text-sm text-ink-muted pointer-coarse:hidden">
            <span className="inline-flex items-center gap-2">
              <Kbd combo="Enter" /> bestätigen
            </span>
            <span className="inline-flex items-center gap-2">
              <Kbd combo="Escape" /> schließen
            </span>
            <span className="inline-flex items-center gap-2">
              <Kbd combo="Mod+Enter" /> speichern
            </span>
            <span className="inline-flex items-center gap-2">
              <Kbd combo="ArrowUp" />
              <Kbd combo="ArrowDown" /> Zeile wechseln
            </span>
            <span className="inline-flex items-center gap-2">
              <Kbd combo="j" /> nächster Beleg
            </span>
          </div>
          <div className="flex flex-wrap gap-3">
            <Button onClick={() => toast({ text: 'Änderungen gespeichert.' })}>Meldung ohne Rückgängig</Button>
            <Button onClick={() => toast({ text: '„Rechnung 2026-117.pdf“ liegt jetzt bei Muster GmbH.', action: { label: 'Ansehen', onSelect: () => undefined } })}>
              Meldung mit Weg dorthin
            </Button>
          </div>
        </div>
      </Section>

      <Section
        title="Leiste unten"
        lead="Am Handy steht die Hauptaktion einer langen Ansicht unten, in Reichweite des Daumens. Die Leiste hält Platz am Seitenende frei, und Meldungen erscheinen über ihr."
      >
        <Button onClick={() => setBottomBar((current) => !current)} aria-pressed={bottomBar}>
          {bottomBar ? 'Leiste ausblenden' : 'Leiste einblenden'}
        </Button>
        {bottomBar ? (
          <BottomBar label="Beispielaktionen">
            <div className="grid grid-cols-2 gap-2">
              <Button onClick={() => setBottomBar(false)}>Ablehnen</Button>
              <Button variant="primary" onClick={() => toast({ text: 'Bestätigt – die Meldung steht über der Leiste.' })}>
                Bestätigen
              </Button>
            </div>
          </BottomBar>
        ) : null}
      </Section>

      <Section title="Zweigeteilt" lead="Ab breiten Bildschirmen nebeneinander: der Beleg bleibt stehen, während die Felder rollen. Schmäler untereinander. Eine Arbeitsseite mit Beleg (WidePage) nimmt dafür die ganze Fensterbreite statt der ruhigen Lesebreite.">
        <SplitView
          ratio="3:2"
          first={
            <div className="grid aspect-[1/1.2] content-start gap-3 rounded-card border border-line bg-sunken px-6 py-6 text-sm text-ink-muted">
              <p className="text-base font-semibold text-ink">Elektro Probe</p>
              <p>Rechnung Nr. 2026-0417 vom 20.10.2026</p>
              <div className="mt-4 grid grid-cols-[1fr_auto] gap-x-6 gap-y-1 tabular-nums">
                <span>Ersatzteil Wechselrichter</span>
                <span className="text-right">1.234,56 €</span>
                <span>USt 20 %</span>
                <span className="text-right">246,91 €</span>
                <span className="font-semibold text-ink">Gesamt</span>
                <span className="text-right font-semibold text-ink">1.481,47 €</span>
              </div>
            </div>
          }
          second={
            <Card className="grid gap-4 px-5 py-5">
              <TextField label="Partner" defaultValue="Elektro Probe" />
              <TextField label="Rechnungsnummer" defaultValue="2026-0417" />
              <DateField label="Belegdatum" defaultValue="2026-10-20" />
              <SelectField label="Kategorie" defaultValue="instandhaltung">
                <option value="instandhaltung">Instandhaltung</option>
                <option value="netz">Netzkosten</option>
              </SelectField>
              <MoneyField label="Netto" value={1234.56} onValueChange={() => undefined} />
              <PercentField label="Steuersatz" value={20} onValueChange={() => undefined} />
              <MoneyField label="Umsatzsteuer" value={246.91} onValueChange={() => undefined} />
              <TextAreaField label="Notiz" />
              <DialogActions className="mt-2">
                <Button variant="primary">
                  Weiter <Kbd combo="Mod+Enter" />
                </Button>
              </DialogActions>
            </Card>
          }
        />
      </Section>

      <Section title="Dateien" lead="Wählen oder hierher ziehen; am Handy öffnet „Foto aufnehmen“ gleich die Kamera. Hochgeladen wird erst durch die Seite.">
        <Card className="grid gap-5 px-5 py-5 sm:grid-cols-2">
          <FilePicker
            label="Belege"
            multiple
            hint={files ?? 'PDF oder Bild, mehrere auf einmal.'}
            onFiles={(chosen) => setFiles(`${chosen.length === 1 ? 'Eine Datei' : `${chosen.length} Dateien`} übernommen.`)}
          />
          <FilePicker label="Beleg fotografieren" capture="environment" accept="image/*" acceptText="Bild" onFiles={() => undefined} />
          <FilePicker label="Bescheid" error="Bitte den Bescheid als PDF anhängen." accept="application/pdf" acceptText="PDF" onFiles={() => undefined} />
          <FilePicker label="Gesperrt" disabled onFiles={() => undefined} hint="Im abgeschlossenen Jahr lassen sich keine Belege mehr anhängen." />
        </Card>
      </Section>

      <Section title="Listen">
        <div className="grid gap-4">
          <RowList>
            <RowButton onClick={() => setOpened('Anna Muster')}>
              <RowTitle title="Anna Muster" sub="anna.muster@example.invalid" />
              <Badge tone="accent">Administrator</Badge>
            </RowButton>
            <Row>
              <RowTitle title="Handy" sub="Hinzugefügt am 29.11.2026. Auch eine lange zweite Zeile bricht neben dem Knopf um, statt ihn darunter zu schieben." />
              <Button size="sm">Entfernen</Button>
            </Row>
          </RowList>
          <EmptyState title="Noch nichts vorhanden" action={<Button variant="primary">Ersten Eintrag anlegen</Button>}>
            Eine leere Liste sagt, was fehlt, und bietet den nächsten Schritt an.
          </EmptyState>
        </div>
      </Section>

      <Section
        title="Gespräch"
        lead="Fragen einer Person rechts, Antworten links; darüber, wer wann. Ein genannter Vorgang ist ein kleiner Link im Text. Während eine Antwort entsteht, sagt eine ruhige Zeile, was gerade geschieht."
      >
        <ol className="grid gap-5">
          <ChatBubble seite="rechts" kopf="Anna Muster · 01.12.2026, 09:14">
            Wie viel Vorsteuer hatten wir im 3. Quartal?
          </ChatBubble>
          <ChatBubble seite="links" kopf="Assistent · 01.12.2026, 09:14">
            Die Vorsteuer im 3. Quartal 2026 beträgt 612,40 € (Kennzahl 060){' '}
            <a href="#gespraech" className={chipLook()}>
              UVA 3. Quartal 2026
            </a>
            .
          </ChatBubble>
          <ChatBubble seite="links" leise kopf="Assistent · 01.12.2026, 09:20 · Keine Antwort">
            Das Sprachmodell antwortet gerade nicht. Bitte die Frage in ein paar Minuten noch einmal stellen.
          </ChatBubble>
        </ol>
        <Thinking>Der Assistent denkt nach … sieht Buchungen an</Thinking>
      </Section>

      <Section
        title="Dialog, Vollbild und Menü"
        lead="Breite Dialoge für Listen öffnen sich zum Beispiel aus den Kennzahlen oben. Das Vollbild ist für die Kamera und das Nachziehen der Ecken eines Fotos; dunkel ist es in beiden Darstellungen."
      >
        <div className="flex flex-wrap gap-3">
          <Button onClick={() => setDialog(true)}>Dialog öffnen</Button>
          <Button onClick={() => setSumDialog('ausgaben')}>Liste im Dialog öffnen</Button>
          <Button onClick={() => setFullScreen('default')}>Vollbild öffnen</Button>
          <Button onClick={() => setFullScreen('camera')}>Vollbild dunkel (Kamera)</Button>
          <Menu
            trigger="Menü öffnen"
            triggerClassName="inline-flex min-h-11 items-center rounded-control border border-line-strong bg-surface px-4 font-medium hover:bg-sunken"
          >
            <MenuLabel>Auswahl</MenuLabel>
            <MenuChoice checked={choice === 'eins'} onSelect={() => setChoice('eins')}>
              Erste Möglichkeit
            </MenuChoice>
            <MenuChoice checked={choice === 'zwei'} onSelect={() => setChoice('zwei')}>
              Zweite Möglichkeit
            </MenuChoice>
            <MenuSeparator />
            <MenuItem onSelect={() => setOpened('Menüpunkt')}>Eine Aktion</MenuItem>
          </Menu>
        </div>
        {dialog ? (
          <Dialog title="Zugang deaktivieren?" description="Ein Dialog stellt eine Frage oder nimmt eine kurze Eingabe entgegen. Escape schließt ihn." onClose={() => setDialog(false)}>
            <TextField label="Begründung" />
            <DialogActions>
              <Button onClick={() => setDialog(false)}>Abbrechen</Button>
              <Button variant="danger" onClick={() => setDialog(false)}>
                Deaktivieren
              </Button>
            </DialogActions>
          </Dialog>
        ) : null}
        {fullScreen ? (
          <FullScreen
            tone={fullScreen}
            title={fullScreen === 'camera' ? 'Scannen' : 'Ecken anpassen'}
            description="Eine Ansicht über den ganzen Bildschirm, etwa für die Kamera oder ein Foto. Escape schließt sie."
            onClose={() => setFullScreen(null)}
            actions={
              <div className="mx-auto flex max-w-3xl justify-end">
                <Button variant={fullScreen === 'camera' ? 'secondary' : 'primary'} onClick={() => setFullScreen(null)}>
                  Fertig
                </Button>
              </div>
            }
          >
            <p className="px-4">Der Inhalt füllt den Platz zwischen der Leiste oben und den Aktionen unten.</p>
          </FullScreen>
        ) : null}
        {sumDialog ? (
          <Dialog
            size="xl"
            title={sumDialog === 'einnahmen' ? 'Einnahmen im Quartal' : 'Ausgaben im Quartal'}
            description="Die Buchungen hinter der Summe."
            onClose={() => setSumDialog(null)}
          >
            <DataTable
              caption={sumDialog === 'einnahmen' ? 'Einnahmen' : 'Ausgaben'}
              dense
              columns={columnsFor(sumDialog === 'einnahmen' ? income : expenses)}
              rows={sumDialog === 'einnahmen' ? income : expenses}
              rowKey={(row) => row.id}
            />
            <DialogActions>
              <Button onClick={() => setSumDialog(null)}>Schließen</Button>
            </DialogActions>
          </Dialog>
        ) : null}
      </Section>
    </>
  )
}
