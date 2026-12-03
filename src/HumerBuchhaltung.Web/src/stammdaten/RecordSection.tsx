import { useQueries, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { errorText } from '../api/queries.ts'
import { regelwerkeQuery } from '../api/regelwerke.ts'
import {
  createRecord,
  deleteRecord,
  stammdatenKey,
  stammdatenQuery,
  updateRecord,
  type StammdatenPath,
  type StoredRecord,
} from '../api/stammdaten.ts'
import { Button } from '../ui/Button.tsx'
import { Dialog } from '../ui/Dialog.tsx'
import { Badge, EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { RowButton, RowList, RowTitle, Section } from '../ui/Layout.tsx'
import { RecordForm } from './RecordForm.tsx'
import { useBereiche } from '../app/bereiche.ts'
import { useJahr } from '../app/mandantContext.ts'
import type { FormContext, Lookup, RegelLabels, ResourceDef } from './resources.ts'
import * as resources from './resources.ts'

const labelOf: Partial<Record<StammdatenPath, ResourceDef['label']>> = {
  kategorien: resources.kategorien.label,
  standorte: resources.standorte.label,
  anlagen: resources.anlagen.label,
  personen: resources.personen.label,
  geschaeftspartner: resources.geschaeftspartner.label,
}

/** Names of the records other records point to, for showing "Standort: Musterwiese" instead of an ID. */
export function useLookup(mandantId: string, paths: StammdatenPath[]): Lookup {
  const results = useQueries({ queries: paths.map((path) => stammdatenQuery(mandantId, path)) })
  return (path, id) => {
    const index = paths.indexOf(path)
    const record = index < 0 ? undefined : results[index]?.data?.find((entry) => entry.id === id)
    return record ? labelOf[path]?.(record.data) : undefined
  }
}

/** One kind of master data: its list, and a dialog for adding, changing and deleting a record. */
export function RecordSection({ mandantId, resource }: { mandantId: string; resource: ResourceDef }) {
  const queryClient = useQueryClient()
  const { data: records, isPending, error, refetch } = useQuery(stammdatenQuery(mandantId, resource.path))
  const references = [...new Set(resource.fields.flatMap((field) => (field.reference ? [field.reference] : [])))]
  const lookup = useLookup(mandantId, references)
  const { data: regelwerke } = useQuery(regelwerkeQuery)
  const regeln: RegelLabels = {
    zeile: (jahr, code) => regelwerke?.find((regelwerk) => regelwerk.jahr === jahr)?.auswertungszeilen.find((zeile) => zeile.code === code)?.label ?? code,
  }
  const { veranlagung, betrieb } = useBereiche(mandantId, useJahr())
  const context: FormContext = { veranlagung, betrieb }
  const [creating, setCreating] = useState(false)
  const [selected, setSelected] = useState<StoredRecord | null>(null)
  const [notice, setNotice] = useState<string | null>(null)

  async function done(text: string) {
    await queryClient.invalidateQueries({ queryKey: stammdatenKey(mandantId, resource.path) })
    setNotice(text)
    setCreating(false)
    setSelected(null)
  }

  return (
    <Section
      title={resource.title}
      lead={typeof resource.lead === 'function' ? resource.lead(context) : resource.lead}
      actions={
        <Button variant="primary" onClick={() => setCreating(true)}>
          {resource.newLabel}
        </Button>
      }
    >
      <div className="grid gap-4">
        {notice ? <Notice kind="success">{notice}</Notice> : null}

        {isPending ? (
          <Loading />
        ) : error ? (
          <div className="grid justify-items-start gap-3">
            <Notice kind="error">{errorText(error)}</Notice>
            <Button onClick={() => void refetch()}>Erneut versuchen</Button>
          </div>
        ) : records.length === 0 ? (
          <EmptyState title={resource.emptyText} />
        ) : (
          <RowList>
            {records.map((record) => (
              <RowButton key={record.id} onClick={() => setSelected(record)}>
                <RowTitle title={resource.label(record.data)} sub={resource.sub?.(record.data, lookup, regeln, context)} />
                <span className="flex flex-wrap gap-1.5 empty:hidden">
                  {(resource.badges?.(record.data) ?? []).map((badge) => (
                    <Badge key={badge}>{badge}</Badge>
                  ))}
                </span>
              </RowButton>
            ))}
          </RowList>
        )}
      </div>

      {creating ? (
        <Dialog title={resource.newLabel} wide onClose={() => setCreating(false)}>
          <RecordForm
            mandantId={mandantId}
            fields={resource.fields}
            data={null}
            submitLabel="Anlegen"
            onCancel={() => setCreating(false)}
            onSubmit={async (data) => {
              const created = await createRecord(mandantId, resource.path, data)
              await done(`${resource.singular} „${resource.label(created.data)}“ angelegt.`)
            }}
          />
        </Dialog>
      ) : null}

      {selected ? (
        <Dialog key={selected.id} title={resource.label(selected.data)} wide onClose={() => setSelected(null)}>
          <RecordForm
            mandantId={mandantId}
            fields={resource.fields}
            data={selected.data}
            submitLabel="Speichern"
            onCancel={() => setSelected(null)}
            onSubmit={async (data) => {
              const updated = await updateRecord(mandantId, resource.path, selected.id, data)
              await done(`Änderungen an „${resource.label(updated.data)}“ gespeichert.`)
            }}
            onDelete={async () => {
              await deleteRecord(mandantId, resource.path, selected.id)
              await done(`${resource.singular} „${resource.label(selected.data)}“ gelöscht.`)
            }}
          />
        </Dialog>
      ) : null}
    </Section>
  )
}
