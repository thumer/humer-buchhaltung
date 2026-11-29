import { useState } from 'react'
import { Button, TextButton } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Badge, EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { CheckField, FieldGroup, PasswordField, SelectField, TextAreaField, TextField } from '../ui/Field.tsx'
import { formatDate } from '../ui/format.ts'
import { Amount, Card, PageHeader, Row, RowButton, RowList, RowTitle, Section } from '../ui/Layout.tsx'
import { Menu, MenuChoice, MenuItem, MenuLabel, MenuSeparator } from '../ui/Menu.tsx'
import { DataTable, type Column } from '../ui/Table.tsx'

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

const sampleColumns: Column<SampleRow>[] = [
  { key: 'date', header: 'Datum', cell: (row) => formatDate(row.date), footer: 'Summe' },
  { key: 'partner', header: 'Partner', cell: (row) => row.partner },
  { key: 'text', header: 'Text', cell: (row) => row.text, hideOnPhone: true },
  { key: 'net', header: 'Netto', align: 'right', cell: (row) => <Amount value={row.net} />, footer: <Amount value={sampleRows.reduce((sum, row) => sum + row.net, 0)} /> },
  { key: 'tax', header: 'USt', align: 'right', hideOnPhone: true, cell: (row) => <Amount value={row.tax} />, footer: <Amount value={sampleRows.reduce((sum, row) => sum + row.tax, 0)} /> },
]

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
  const [dialog, setDialog] = useState(false)
  const [dense, setDense] = useState(false)
  const [choice, setChoice] = useState('eins')
  const [opened, setOpened] = useState<string | null>(null)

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

      <Section title="Hinweise">
        <div className="grid gap-3">
          <Notice kind="success">Änderungen gespeichert.</Notice>
          <Notice kind="warning">Der Zugang ist angelegt, aber die Einladung konnte nicht gesendet werden.</Notice>
          <Notice kind="error">Das hat nicht funktioniert. Bitte die Verbindung prüfen und erneut versuchen.</Notice>
          <Notice>Ein neutraler Hinweis.</Notice>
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
        lead="Ruhig als Standard, dicht für lange Listen. Eine Zeile öffnet sich mit Klick oder Enter."
        actions={<Button onClick={() => setDense((current) => !current)}>{dense ? 'Ruhig anzeigen' : 'Dicht anzeigen'}</Button>}
      >
        <DataTable caption="Beispielbuchungen" columns={sampleColumns} rows={sampleRows} rowKey={(row) => row.id} dense={dense} onOpen={(row) => setOpened(row.text)} />
        {opened ? <p className="mt-2 text-sm text-ink-muted">Geöffnet: {opened}</p> : null}
      </Section>

      <Section title="Listen">
        <div className="grid gap-4">
          <RowList>
            <RowButton onClick={() => setOpened('Anna Muster')}>
              <RowTitle title="Anna Muster" sub="anna.muster@example.invalid" />
              <Badge tone="accent">Administrator</Badge>
            </RowButton>
            <Row>
              <RowTitle title="Handy" sub="Hinzugefügt am 29.11.2026" />
              <Button size="sm">Entfernen</Button>
            </Row>
          </RowList>
          <EmptyState title="Noch nichts vorhanden" action={<Button variant="primary">Ersten Eintrag anlegen</Button>}>
            Eine leere Liste sagt, was fehlt, und bietet den nächsten Schritt an.
          </EmptyState>
        </div>
      </Section>

      <Section title="Dialog und Menü">
        <div className="flex flex-wrap gap-3">
          <Button onClick={() => setDialog(true)}>Dialog öffnen</Button>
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
      </Section>
    </>
  )
}
