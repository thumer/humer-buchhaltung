import { useNavigate } from '@tanstack/react-router'
import { MessageCircleQuestion } from 'lucide-react'
import { useState } from 'react'
import { useCreateThread } from '../api/assistent.ts'
import type { Pruefhinweis, PruefVerweis } from '../api/pruefung.ts'
import { errorText } from '../api/queries.ts'
import { Button } from '../ui/Button.tsx'
import { schwereTitel } from './texte.ts'

/** The longest title a thread takes. */
const titelLaenge = 120

/**
 * Opens a new thread of the Assistent about one Prüfhinweis and goes there with the question as a draft in the field: nothing
 * goes to the language model until the person has read it and sends it. The thread keeps the way back to the hint; the
 * decision „bewusst so“ stays on this page.
 */
export function ImAssistentenKlaeren({ mandantId, jahr, zeitraum, hinweis }: { mandantId: string; jahr: number; zeitraum: string | null; hinweis: Pruefhinweis }) {
  const create = useCreateThread(mandantId)
  const navigate = useNavigate()
  const [fehler, setFehler] = useState<string | null>(null)

  function oeffnen() {
    setFehler(null)
    // A conjecture's title says already where it comes from („Von der KI vermutet: …“).
    const titel = hinweis.quelle === 'Assistent' ? hinweis.titel : `Prüfhinweis: ${hinweis.titel}`
    create.mutate(
      { titel: titel.length > titelLaenge ? `${titel.slice(0, titelLaenge - 1)}…` : titel, pruefhinweis: { jahr, zeitraum, schluessel: hinweis.schluessel } },
      {
        onSuccess: (thread) =>
          void navigate({
            to: '/m/$mandantId/assistent/$threadId',
            params: { mandantId, threadId: thread.kopf.id },
            search: { jahr },
            state: { entwurf: frage(hinweis) },
          }),
        onError: (error) => setFehler(errorText(error, 'Der Thread ließ sich nicht anlegen.')),
      },
    )
  }

  return (
    <>
      <Button size="sm" variant="ghost" onClick={oeffnen} disabled={create.isPending}>
        <MessageCircleQuestion aria-hidden="true" className="size-4" />
        Im Assistenten klären
      </Button>
      {fehler ? <span className="basis-full text-sm text-danger">{fehler}</span> : null}
    </>
  )
}

/**
 * The draft of the question: the hint as the page shows it, with the IDs the Assistent reads the records by. Its text is marked
 * as a quote – for a conjecture it is the words of a language model, not the person's.
 */
export function frage(hinweis: Pruefhinweis): string {
  const art = hinweis.quelle === 'Assistent' ? 'diese Vermutung der KI-Durchsicht' : `diesen Prüfhinweis (${schwereTitel[hinweis.schwere]})`
  const betrifft = hinweis.verweise.map(verweisText)
  return [
    `Bitte hilf mir, ${art} zu verstehen: „${hinweis.titel}“.`,
    `Der Hinweis lautet: „${hinweis.text}“`,
    betrifft.length > 0 ? `Betrifft: ${betrifft.join('; ')}.` : null,
    'Was spricht dafür, dass es so stimmt, und was sollte ich mir ansehen? Bitte nenne die Vorgänge, auf die du dich stützt.',
  ]
    .filter((teil): teil is string => teil !== null)
    .join('\n\n')
}

function verweisText(verweis: PruefVerweis): string {
  switch (verweis.art) {
    case 'Buchung':
      return `Buchung ${verweis.bezeichnung} (Kennung ${verweis.kennung})`
    case 'Beleg':
      return `Beleg ${verweis.bezeichnung} (Kennung ${verweis.kennung})`
    default:
      return verweis.bezeichnung
  }
}
