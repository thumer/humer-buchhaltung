import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useState } from 'react'
import { bankOffenePostenQuery, bankregelnQuery, useRegelLoeschen, type BankregelView } from '../api/bank.ts'
import { errorText } from '../api/queries.ts'
import { Button } from '../ui/Button.tsx'
import { Disclosure } from '../ui/Disclosure.tsx'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { formatCount, formatDate } from '../ui/format.ts'
import { Amount } from '../ui/Layout.tsx'
import { useToast } from '../ui/Toast.tsx'
import { formatIban, grundText, merkmalText } from './texte.ts'

/**
 * „Noch zu klären“: the open items of an account for the days its statements cover – lines nobody cleared, and Buchungen
 * paid through the bank in those days that no line pays. Asked only when opened.
 */
export function OffenePosten({ mandantId, kontoId }: { mandantId: string; kontoId: string }) {
  const [offen, setOffen] = useState(false)
  const posten = useQuery({ ...bankOffenePostenQuery(mandantId, kontoId), enabled: offen })

  return (
    <Disclosure
      label="Noch zu klären"
      summary="Ungeklärte Bankzeilen und Buchungen, die über die Bank bezahlt sind, aber keine Bankzeile haben."
      open={offen}
      onOpenChange={setOffen}
    >
      {posten.isPending ? (
        <Loading>Was noch zu klären ist, wird zusammengestellt …</Loading>
      ) : posten.isError ? (
        <Notice kind="error">{errorText(posten.error)}</Notice>
      ) : (
        <div className="grid gap-4">
          <p>
            {posten.data.bankzeilen.length === 0
              ? 'Jede Bankzeile ist geklärt.'
              : `${formatCount(posten.data.bankzeilen.length, 'Bankzeile ist', 'Bankzeilen sind')} noch ungeklärt; sie stehen oben unter „Ungeklärt“.`}
          </p>
          {posten.data.von && posten.data.bis ? (
            <div className="grid gap-2">
              <p className="text-ink-muted">
                Über die Bank bezahlt, aber ohne Bankzeile in den Tagen, die die Auszüge abdecken (
                {(posten.data.abschnitte ?? [{ von: posten.data.von, bis: posten.data.bis }])
                  .map((abschnitt) => `${formatDate(abschnitt.von)} bis ${formatDate(abschnitt.bis)}`)
                  .join(', ')}
                ):
              </p>
              {posten.data.buchungenOhneBankzeile.length === 0 ? (
                <p>Keine. Jede dieser Buchungen hat ihre Bankzeile.</p>
              ) : (
                <ul className="divide-y divide-line rounded-card border border-line">
                  {posten.data.buchungenOhneBankzeile.map((buchung) => (
                    <li key={buchung.buchungId} className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1 px-4 py-3">
                      <span className="grid min-w-0 gap-0.5">
                        <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: buchung.buchungId }} className="[overflow-wrap:anywhere]">
                          {buchung.belegnummer} · {buchung.partnerName}
                        </Link>
                        <span className="text-sm text-ink-muted">
                          {buchung.art}
                          {buchung.zahlungsdatum ? `, bezahlt am ${formatDate(buchung.zahlungsdatum)}` : ''}
                        </span>
                      </span>
                      <Amount value={buchung.brutto} />
                    </li>
                  ))}
                </ul>
              )}
            </div>
          ) : (
            <p className="text-ink-muted">Noch kein Auszug importiert; ohne Zeitraum lässt sich nichts vergleichen.</p>
          )}
        </div>
      )}
    </Disclosure>
  )
}

/** What a rule proposes, in words. */
function vorschlagDerRegel(regel: BankregelView): string {
  if (regel.ergebnis === 'KeinGeschaeftsfall') return `Kein Geschäftsfall${regel.grund ? `: ${grundText[regel.grund]}` : ''}`
  return [regel.partnerName ?? 'Partner', regel.kategorieName, regel.art].filter(Boolean).join(' · ')
}

/** The rules learned from „Regel merken“, with what each proposes; a rule that misleads is deleted here. */
export function GelernteRegeln({ mandantId }: { mandantId: string }) {
  const [offen, setOffen] = useState(false)
  const regeln = useQuery({ ...bankregelnQuery(mandantId), enabled: offen })
  const loeschen = useRegelLoeschen(mandantId)
  const toast = useToast()

  return (
    <Disclosure
      label="Gelernte Regeln"
      summary="Was „Regel merken“ gelernt hat: welche IBAN, welcher Name oder Text welchen Vorschlag bringt."
      open={offen}
      onOpenChange={setOffen}
    >
      {regeln.isPending ? (
        <Loading>Die Regeln werden geladen …</Loading>
      ) : regeln.isError ? (
        <Notice kind="error">{errorText(regeln.error)}</Notice>
      ) : regeln.data.length === 0 ? (
        <p className="text-ink-muted">Noch keine Regel. Beim Zuordnen oder Markieren „Regel merken“ wählen, dann kommt der Vorschlag beim nächsten Mal von selbst.</p>
      ) : (
        <ul className="divide-y divide-line rounded-card border border-line">
          {regeln.data.map((regel) => (
            <li key={regel.id} className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 px-4 py-3">
              <span className="grid min-w-0 flex-[1_1_14rem] gap-0.5">
                <span className="[overflow-wrap:anywhere]">
                  <span className="text-ink-muted">{merkmalText[regel.merkmal]}</span> {regel.merkmal === 'GegenIban' ? formatIban(regel.wert) : regel.wert}
                </span>
                <span className="font-semibold [overflow-wrap:anywhere]">→ {vorschlagDerRegel(regel)}</span>
                <span className="text-sm text-ink-muted">
                  Gelernt am {formatDate(regel.gelerntAm)}
                  {regel.gelerntVon ? ` von ${regel.gelerntVon}` : ''}
                </span>
              </span>
              <Button
                size="sm"
                variant="ghost"
                disabled={loeschen.isPending}
                onClick={() =>
                  loeschen.mutate(
                    { id: regel.id, version: regel.version },
                    {
                      onSuccess: () => toast({ text: 'Regel gelöscht. Künftige Zeilen bekommen diesen Vorschlag nicht mehr von selbst.' }),
                      onError: (error) => toast({ text: errorText(error, 'Die Regel ließ sich nicht löschen.') }),
                    },
                  )
                }
              >
                Löschen
              </Button>
            </li>
          ))}
        </ul>
      )}
    </Disclosure>
  )
}
