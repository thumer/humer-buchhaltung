import { ArrowRight, CalendarClock, CircleCheck, ClipboardList, Clock, FilePen, FileSearch, Gauge, Handshake, Inbox, ListPlus, Paperclip, type LucideIcon } from 'lucide-react'
import { useId } from 'react'
import { Button } from '../../../ui/Button.tsx'
import { Card } from '../../../ui/Layout.tsx'
import type { NaechsterSchritt } from '../../../api/offenePunkte.ts'
import type { Schritt } from './naechsterSchritt.ts'
import { useGeheZu } from './ziele.ts'

const symbole: Record<NaechsterSchritt, LucideIcon> = {
  Eingang: Inbox,
  Belege: FileSearch,
  Frist: CalendarClock,
  Kleinunternehmer: Gauge,
  Sozialversicherung: Gauge,
  Ueberfaellig: Clock,
  Abrechnen: Handshake,
  Entwurf: FilePen,
  Fehlend: ListPlus,
  OhneBeleg: Paperclip,
  Veranlagung: ClipboardList,
  Erledigt: CircleCheck,
}

/**
 * The one step that helps most right now, in plain words, with the main action of the page.
 * On a phone „Beleg aufnehmen“ above is the main action, so the step's button is a quieter one there.
 */
export function NaechsterSchrittCard({ schritt }: { schritt: Schritt }) {
  const gehe = useGeheZu()
  const titelId = useId()
  const Symbol = symbole[schritt.art]
  const aktion = schritt.aktion

  return (
    <section aria-labelledby={titelId} className="mt-8">
      <Card className="px-5 py-6 sm:px-7 sm:py-7">
        <div className="flex items-start gap-4">
          {/* On a phone the words need the width more than the symbol. */}
          <span aria-hidden="true" className="grid size-11 shrink-0 place-items-center rounded-full bg-accent-soft text-accent max-sm:hidden">
            <Symbol className="size-6" />
          </span>
          <div className="min-w-0 flex-1">
            <p className="text-[0.9375rem] text-ink-muted">{schritt.art === 'Erledigt' ? 'Stand heute' : 'Als Nächstes'}</p>
            <h2 id={titelId} className="mt-0.5 text-2xl leading-snug font-semibold tracking-tight [overflow-wrap:anywhere]">
              {schritt.titel}
            </h2>
            <p className="mt-2 max-w-prose text-ink-muted">{schritt.text}</p>
          </div>
        </div>
        {aktion ? (
          <div className="mt-6 sm:pl-15">
            <Button variant="primary" className="max-sm:hidden" onClick={() => gehe(aktion.ziel)}>
              {aktion.label}
              <ArrowRight aria-hidden="true" className="size-5" />
            </Button>
            <Button className="w-full sm:hidden" onClick={() => gehe(aktion.ziel)}>
              {aktion.label}
              <ArrowRight aria-hidden="true" className="size-5" />
            </Button>
          </div>
        ) : null}
      </Card>
    </section>
  )
}
