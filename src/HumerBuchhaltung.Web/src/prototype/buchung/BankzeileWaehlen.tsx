import { useQueries, useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useState } from 'react'
import { bankSucheQuery, bankUebersichtQuery, bankzeilenQuery, useZuordnen, type Bankbewegung, type BankkontoStand } from '../../api/bank.ts'
import type { BuchungView } from '../../api/buchungen.ts'
import { errorText } from '../../api/queries.ts'
import { tagWaehlbar, ZahlungstagWahl } from '../../bank/Dialoge.tsx'
import { kurzText } from '../../bank/texte.ts'
import { Button } from '../../ui/Button.tsx'
import { Dialog, DialogActions } from '../../ui/Dialog.tsx'
import { Badge, Loading, Notice } from '../../ui/Feedback.tsx'
import { TextField } from '../../ui/Field.tsx'
import { formatDate, formatEuro, parseAmount } from '../../ui/format.ts'
import { Amount } from '../../ui/Layout.tsx'
import { bruttoVon, fehlerText, gleicherBetrag, nochOhneBankzeile } from './zahlungRegeln.ts'

interface Kandidat {
  zeile: Bankbewegung
  konto: BankkontoStand
  gleich: boolean
}

/**
 * „Bankzeile verknüpfen“: the ungeklärte Bankzeilen of the Mandant's accounts in the direction of the Buchung, those with
 * the amount that is still missing first. Choosing one shows Buchung and Bankzeile side by side with what will happen, in
 * the words of the bank page's own search for that line, and „Zahlungsdatum der Bank übernehmen“ exactly where the server
 * allows it; „Verknüpfen“ assigns the line to this one Buchung with the same call as the bank page.
 */
export function BankzeileWaehlen({
  mandantId,
  buchung,
  onVerknuepft,
  onClose,
}: {
  mandantId: string
  buchung: BuchungView
  onVerknuepft: (zeile: Bankbewegung) => void
  onClose: () => void
}) {
  const uebersicht = useQuery(bankUebersichtQuery(mandantId))
  const konten = (uebersicht.data?.konten ?? []).filter((konto) => konto.isActive)
  const listen = useQueries({ queries: konten.map((konto) => bankzeilenQuery(mandantId, konto.id, 'Offen')) })
  const [suche, setSuche] = useState('')
  const [gewaehlt, setGewaehlt] = useState<Kandidat | null>(null)

  const fehlt = nochOhneBankzeile(buchung)
  const richtung = Math.sign(fehlt)
  const laedt = uebersicht.isPending || listen.some((liste) => liste.isPending)
  const fehler = uebersicht.error ?? listen.find((liste) => liste.error)?.error

  // Only lines no step has cleared yet, in the direction the Buchung's money flows; the missing amount first, then the newest.
  // The server proposes Buchungen for a line, but has no search from the Buchung's side for lines; until it has, this
  // order of the lines it sent stays here. What the chosen line would do, the server says (its search below).
  const kandidaten: Kandidat[] = konten
    .flatMap((konto, index) =>
      (listen[index]?.data?.zeilen ?? [])
        .filter((zeile) => zeile.stand === 'Offen' && Math.sign(zeile.betrag) === richtung)
        .map((zeile) => ({ zeile, konto, gleich: gleicherBetrag(zeile.betrag, fehlt) })),
    )
    .sort((a, b) => Number(b.gleich) - Number(a.gleich) || b.zeile.buchungsdatum.localeCompare(a.zeile.buchungsdatum))

  const text = suche.trim().toLocaleLowerCase('de-AT')
  const betrag = parseAmount(suche)
  const gefunden = text
    ? kandidaten.filter(
        ({ zeile, konto }) =>
          (betrag !== null && gleicherBetrag(zeile.betrag, betrag)) ||
          zeile.text.toLocaleLowerCase('de-AT').includes(text) ||
          konto.label.toLocaleLowerCase('de-AT').includes(text),
      )
    : kandidaten

  const titel = 'Bankzeile verknüpfen'
  const beschreibung = `${buchung.belegnummer} · ${buchung.partnerName} · noch ohne Bankzeile ${formatEuro(Math.abs(fehlt))}`

  if (gewaehlt) {
    return (
      <Dialog title={titel} description={beschreibung} size="lg" onClose={onClose}>
        <Bestaetigen mandantId={mandantId} buchung={buchung} kandidat={gewaehlt} onZurueck={() => setGewaehlt(null)} onVerknuepft={onVerknuepft} onClose={onClose} />
      </Dialog>
    )
  }

  return (
    <Dialog title={titel} description={beschreibung} size="lg" onClose={onClose}>
      <div className="grid gap-5">
        <TextField
          label="Suchen"
          type="search"
          autoComplete="off"
          placeholder="Betrag oder Text der Bankzeile"
          hint={`Ungeklärte Bankzeilen, die ${richtung < 0 ? 'vom Konto abgehen' : 'auf dem Konto eingehen'}.`}
          value={suche}
          onChange={(event) => setSuche(event.target.value)}
          autoFocus
        />

        {laedt ? (
          <Loading>Die Bankzeilen werden geladen …</Loading>
        ) : fehler ? (
          <Notice kind="error">{errorText(fehler, 'Die Bankzeilen konnten nicht geladen werden.')}</Notice>
        ) : gefunden.length === 0 ? (
          <p className="text-ink-muted">
            {kandidaten.length === 0 ? 'Gerade ist keine Bankzeile in dieser Richtung ungeklärt.' : 'Keine ungeklärte Bankzeile passt zur Suche.'} Neue Auszüge kommen auf der{' '}
            <Link to="/m/$mandantId/bank" params={{ mandantId }}>
              Bankseite
            </Link>{' '}
            dazu.
          </p>
        ) : (
          <ul aria-label="Ungeklärte Bankzeilen" className="max-h-[min(24rem,50dvh)] divide-y divide-line overflow-y-auto rounded-card border border-line">
            {gefunden.map((kandidat) => (
              <li key={kandidat.zeile.id}>
                <button
                  type="button"
                  onClick={() => setGewaehlt(kandidat)}
                  className="grid w-full gap-1 px-4 py-3 text-left hover:bg-sunken focus-visible:-outline-offset-2"
                >
                  <span className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
                    <span className="flex flex-wrap items-center gap-2 text-sm text-ink-muted">
                      <span className="tabular-nums">{formatDate(kandidat.zeile.buchungsdatum)}</span>
                      {kandidat.gleich ? <Badge tone="accent">gleicher Betrag</Badge> : null}
                    </span>
                    <Amount value={kandidat.zeile.betrag} className="font-semibold" />
                  </span>
                  <span className="line-clamp-2 [overflow-wrap:anywhere]">{kurzText(kandidat.zeile)}</span>
                  <span className="text-sm text-ink-muted [overflow-wrap:anywhere]">{kandidat.konto.label}</span>
                </button>
              </li>
            ))}
          </ul>
        )}

        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
        </DialogActions>
      </div>
    </Dialog>
  )
}

/** Buchung and Bankzeile side by side (stacked on a phone), what assigning will do, and „Verknüpfen“. */
function Bestaetigen({
  mandantId,
  buchung,
  kandidat,
  onZurueck,
  onVerknuepft,
  onClose,
}: {
  mandantId: string
  buchung: BuchungView
  kandidat: Kandidat
  onZurueck: () => void
  onVerknuepft: (zeile: Bankbewegung) => void
  onClose: () => void
}) {
  const { zeile, konto } = kandidat
  const zuordnen = useZuordnen(mandantId)
  // The bank page's own search for this line names the Buchung with what assigning would change, in the server's words.
  const suche = useQuery(bankSucheQuery(mandantId, zeile.id, buchung.belegnummer))
  const posten = suche.data?.find((treffer) => treffer.buchung.buchungId === buchung.id)?.buchung
  // Chosen beforehand where the server allows it (`zahlungsdatumUebernehmbar`); the person may still keep the Buchung's day.
  const [datumUebernehmen, setDatumUebernehmen] = useState(true)
  const [fehler, setFehler] = useState<string | null>(null)

  const fehlt = nochOhneBankzeile(buchung)
  const zuViel = Math.round(Math.abs(zeile.betrag) * 100) > Math.round(Math.abs(fehlt) * 100)
  const teilzahlung = !zuViel && !gleicherBetrag(zeile.betrag, fehlt)
  const tagwahl = !zuViel && !teilzahlung && posten !== undefined && tagWaehlbar([posten])
  const bankTag = formatDate(zeile.buchungsdatum)

  const folge = zuViel
    ? null
    : teilzahlung
      ? `Teilzahlung: Die Bankzeile deckt ${formatEuro(Math.abs(zeile.betrag))} von ${formatEuro(Math.abs(fehlt))}, die noch fehlen. Bezahlt ist die Buchung erst, wenn alles da ist – am Tag der letzten Bankzeile.`
      : tagwahl && buchung.zahlungsdatum
        ? datumUebernehmen
          ? `Die Bankzeile kommt dazu; die Buchung gilt dann als bezahlt am ${bankTag} laut Bank statt am ${formatDate(buchung.zahlungsdatum)}.`
          : `Die Bankzeile kommt dazu; die Buchung bleibt bezahlt am ${formatDate(buchung.zahlungsdatum)}.`
        : // The server's sentence, with the reason when the day of a Buchung paid on another day may not change.
          (posten?.hinweis ??
          (buchung.zahlungsdatum
            ? buchung.zahlungsdatum === zeile.buchungsdatum
              ? 'Schon mit diesem Tag bezahlt; nur die Bankzeile kommt dazu.'
              : `Laut Buchung bezahlt am ${formatDate(buchung.zahlungsdatum)}, laut Bank am ${bankTag}; der Tag der Buchung bleibt.`
            : `Wird bezahlt am ${bankTag} über die Bank.`))

  function verknuepfen() {
    setFehler(null)
    zuordnen.mutate(
      [{ bewegungId: zeile.id, version: zeile.version, posten: [{ buchungId: buchung.id, betrag: null }], zahlungsdatumUebernehmen: tagwahl && datumUebernehmen, merken: false }],
      {
        onSuccess: (zeilen) => {
          const neu = zeilen[0]
          if (neu) onVerknuepft(neu)
        },
        onError: (error) => setFehler(fehlerText(error)),
      },
    )
  }

  return (
    <div className="grid gap-5">
      <div className="grid gap-3 sm:grid-cols-2">
        <section aria-label="Buchung" className="grid content-start gap-1 rounded-card border border-line p-4">
          <span className="text-sm text-ink-muted">Buchung</span>
          <span className="font-semibold [overflow-wrap:anywhere]">
            {buchung.belegnummer} · {buchung.partnerName}
          </span>
          <span className="text-sm text-ink-muted">
            {buchung.art} vom {formatDate(buchung.belegdatum)}
          </span>
          <span>
            brutto <Amount value={bruttoVon(buchung)} />
          </span>
          <span className="text-sm text-ink-muted">
            {buchung.zahlungsdatum ? `Bezahlt am ${formatDate(buchung.zahlungsdatum)}` : 'Unbezahlt'}
            {!gleicherBetrag(fehlt, bruttoVon(buchung)) ? ` · noch ohne Bankzeile ${formatEuro(Math.abs(fehlt))}` : ''}
          </span>
        </section>
        <section aria-label="Bankzeile" className="grid content-start gap-1 rounded-card border border-line p-4">
          <span className="flex flex-wrap items-center gap-2 text-sm text-ink-muted">
            Bankzeile vom {formatDate(zeile.buchungsdatum)}
            {kandidat.gleich ? <Badge tone="accent">gleicher Betrag</Badge> : null}
          </span>
          <span className="font-semibold [overflow-wrap:anywhere]">{kurzText(zeile)}</span>
          <span className="text-sm text-ink-muted [overflow-wrap:anywhere]">{konto.label}</span>
          <span>
            <Amount value={zeile.betrag} />
          </span>
        </section>
      </div>

      {zuViel ? (
        <Notice kind="warning">
          Die Bankzeile ist höher als der Betrag, der dieser Buchung noch fehlt ({formatEuro(Math.abs(fehlt))}). Bezahlt sie mehrere Buchungen auf einmal, wird sie auf der{' '}
          <Link to="/m/$mandantId/bank" params={{ mandantId }} search={{ konto: konto.id }}>
            Bankseite
          </Link>{' '}
          mit „Andere Buchung …“ aufgeteilt.
        </Notice>
      ) : (
        <div className="grid gap-1">
          <p className="font-semibold">Was passiert</p>
          {suche.isPending ? <Loading>Wird geprüft …</Loading> : <p>{folge}</p>}
          <p className="text-sm text-ink-muted">Die Bankzeile gilt dann als geklärt. Solange das Jahr nicht abgeschlossen ist, lässt sich das mit „Verknüpfung lösen“ wieder lösen.</p>
        </div>
      )}

      {tagwahl && posten ? <ZahlungstagWahl posten={[posten]} banktag={zeile.buchungsdatum} checked={datumUebernehmen} onChange={setDatumUebernehmen} /> : null}

      {fehler ? <Notice kind="error">{fehler}</Notice> : null}

      <DialogActions>
        <Button onClick={onZurueck} autoFocus={zuViel}>Andere Bankzeile</Button>
        <Button onClick={onClose}>Abbrechen</Button>
        <Button variant="primary" disabled={zuViel || zuordnen.isPending || suche.isPending} onClick={verknuepfen} autoFocus={!zuViel}>
          {zuordnen.isPending ? 'Wird verknüpft …' : 'Verknüpfen'}
        </Button>
      </DialogActions>
    </div>
  )
}
