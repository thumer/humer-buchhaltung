import { useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import {
  bankSucheQuery,
  bankzeilenQuery,
  useKeinGeschaeftsfall,
  useVorschlagAusZeile,
  useZuordnen,
  type BankBuchungTreffer,
  type Bankbewegung,
  type BankNeueBuchung,
  type BankVorschlag,
  type BankVorschlagPosten,
  type KeinGeschaeftsfallGrund,
} from '../api/bank.ts'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import { useEchteStammdaten } from '../prototype/buchung/echteDaten.ts'
import { Button } from '../ui/Button.tsx'
import { ChoiceCards } from '../ui/ChoiceCards.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Badge, Loading, Notice } from '../ui/Feedback.tsx'
import { CheckField, MoneyField, SelectField, TextAreaField, TextField } from '../ui/Field.tsx'
import { formatCount, formatDate, formatEuro } from '../ui/format.ts'
import { Amount } from '../ui/Layout.tsx'
import { grundWahl, kurzText, vorschlagTitel } from './texte.ts'

// The dialogs of the bank page: each step on a line is confirmed here by a person, with what it will do said beforehand.
// Nothing is assigned, booked or marked without „Zuordnen“, „In den Eingang legen“ or „Speichern“.

/** The server's sentences for a refused step: those of the fields named, the rest, or its message. */
function fehlerVon(error: unknown, felder: readonly string[] = []): { feld: Record<string, string>; allgemein: string | null } {
  if (error instanceof ApiError) {
    const feld: Record<string, string> = {}
    const rest: string[] = []
    for (const [key, messages] of Object.entries(error.fieldErrors)) {
      if (felder.includes(key)) feld[key] = messages.join(' ')
      else rest.push(...messages)
    }
    if (Object.keys(feld).length > 0 || rest.length > 0) return { feld, allgemein: rest.length > 0 ? rest.join(' ') : null }
  }
  return { feld: {}, allgemein: errorText(error, 'Das hat nicht geklappt. Bitte noch einmal versuchen.') }
}

const merkenHinweis = 'Künftige Zeilen mit derselben IBAN, demselben Namen oder Text bekommen denselben Vorschlag. Bestätigt wird trotzdem jedes Mal.'

/** The line a dialog is about, in one sentence. */
function zeileBeschreibung(zeile: Bankbewegung) {
  return `${formatDate(zeile.buchungsdatum)} · ${formatEuro(zeile.betrag)} · ${kurzText(zeile)}`
}

/** A Buchung of a proposal or a search: number, partner, date, amounts and what assigning would change. */
export function PostenZeile({ posten, mitBetrag = true }: { posten: BankVorschlagPosten; mitBetrag?: boolean }) {
  return (
    <div className="grid gap-0.5">
      <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-0.5">
        <span className="min-w-0 font-semibold [overflow-wrap:anywhere]">
          {posten.belegnummer} · {posten.partnerName}
        </span>
        {mitBetrag ? <Amount value={posten.betrag} /> : null}
      </div>
      <span className="text-sm text-ink-muted">
        {posten.art} vom {formatDate(posten.belegdatum)} · brutto {formatEuro(posten.brutto)}
        {/* `offen` carries the sign of the account; only a part already covered by a bank line makes it worth a word. */}
        {Math.abs(posten.offen) !== Math.abs(posten.brutto) ? ` · davon noch ohne Bankzeile ${formatEuro(Math.abs(posten.offen))}` : ''}
        {posten.rechnungNummer ? ` · Rechnung ${posten.rechnungNummer}` : ''}
      </span>
      {posten.hinweis ? <span className="text-sm">{posten.hinweis}</span> : null}
    </div>
  )
}

/** Whether a Buchung is paid already on another day than the line's: then the person decides which day counts. */
const andererZahlungstag = (posten: readonly BankVorschlagPosten[], zeile: Bankbewegung) =>
  posten.some((eintrag) => eintrag.zahlungsdatum !== null && eintrag.zahlungsdatum !== zeile.buchungsdatum)

/** Assigning a line as a proposal shows it: one Buchung, several (Sammelzahlung) or part of one (Teilzahlung). */
export function ZuordnenDialog({
  mandantId,
  zeile,
  vorschlag,
  onDone,
  onClose,
}: {
  mandantId: string
  zeile: Bankbewegung
  vorschlag: BankVorschlag
  onDone: (zeilen: Bankbewegung[]) => void
  onClose: () => void
}) {
  const zuordnen = useZuordnen(mandantId)
  const [merken, setMerken] = useState(false)
  const [zahlungsdatum, setZahlungsdatum] = useState(false)
  const [fehler, setFehler] = useState<string | null>(null)
  const anderer = andererZahlungstag(vorschlag.posten, zeile)

  function senden(event: FormEvent) {
    event.preventDefault()
    setFehler(null)
    zuordnen.mutate(
      [
        {
          bewegungId: zeile.id,
          version: zeile.version,
          posten: vorschlag.posten.map((posten) => ({ buchungId: posten.buchungId, betrag: posten.betrag })),
          zahlungsdatumUebernehmen: anderer && zahlungsdatum,
          merken,
        },
      ],
      { onSuccess: onDone, onError: (error) => setFehler(fehlerVon(error).allgemein) },
    )
  }

  const erklaerung =
    vorschlag.art === 'Sammelzahlung'
      ? `Die Zeile bezahlt ${formatCount(vorschlag.posten.length, 'Buchung', 'Buchungen')} auf einmal.`
      : vorschlag.art === 'Teilzahlung'
        ? 'Die Zeile bezahlt einen Teil der Buchung; den Rest deckt eine spätere Zahlung.'
        : 'Die Zeile bezahlt diese Buchung.'

  return (
    <Dialog title={`${vorschlagTitel[vorschlag.art]} zuordnen`} description={zeileBeschreibung(zeile)} onClose={onClose}>
      <form onSubmit={senden} noValidate className="grid gap-5">
        <p>{erklaerung} Die Zahlung wird bei der Buchung vermerkt; das lässt sich zurücknehmen, solange nichts davon gemeldet ist.</p>
        <ul className="divide-y divide-line rounded-card border border-line">
          {vorschlag.posten.map((posten) => (
            <li key={posten.buchungId} className="px-4 py-3">
              <PostenZeile posten={posten} />
            </li>
          ))}
        </ul>
        {anderer ? (
          <CheckField
            label="Zahlungsdatum der Bank übernehmen"
            hint={`Die Buchung hat schon ein anderes Zahlungsdatum. Angehakt gilt der ${formatDate(zeile.buchungsdatum)} laut Bank.`}
            checked={zahlungsdatum}
            onChange={(event) => setZahlungsdatum(event.target.checked)}
          />
        ) : null}
        <CheckField label="Regel merken" hint={merkenHinweis} checked={merken} onChange={(event) => setMerken(event.target.checked)} />
        {fehler ? <Notice kind="error">{fehler}</Notice> : null}
        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          <Button type="submit" variant="primary" disabled={zuordnen.isPending} autoFocus>
            {zuordnen.isPending ? 'Wird zugeordnet …' : 'Zuordnen'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}

/**
 * „Andere Buchung …“: searching Buchungen that could take the line (confirmed, in its direction, not fully paid) and
 * choosing one, or several for a Sammelzahlung with the part each gets. One Buchung with more open than the line is a
 * Teilzahlung by itself.
 */
export function AndereBuchungDialog({
  mandantId,
  zeile,
  onDone,
  onClose,
}: {
  mandantId: string
  zeile: Bankbewegung
  onDone: (zeilen: Bankbewegung[]) => void
  onClose: () => void
}) {
  const zuordnen = useZuordnen(mandantId)
  const [text, setText] = useState('')
  const [suche, setSuche] = useState('')
  const treffer = useQuery(bankSucheQuery(mandantId, zeile.id, suche))
  const [gewaehlt, setGewaehlt] = useState<{ treffer: BankBuchungTreffer; betrag: number | null }[]>([])
  const [merken, setMerken] = useState(false)
  const [zahlungsdatum, setZahlungsdatum] = useState(false)
  const [fehler, setFehler] = useState<string | null>(null)

  const posten = gewaehlt.map((eintrag) => eintrag.treffer.buchung)
  const anderer = andererZahlungstag(posten, zeile)
  const mehrere = gewaehlt.length > 1
  const summe = gewaehlt.reduce((bisher, eintrag) => bisher + Math.round((eintrag.betrag ?? 0) * 100), 0) / 100
  const passt = !mehrere || Math.round(summe * 100) === Math.round(zeile.betrag * 100)
  const einzeln = gewaehlt.length === 1 ? gewaehlt[0]?.treffer.buchung : undefined

  function umschalten(eintrag: BankBuchungTreffer, an: boolean) {
    setFehler(null)
    setGewaehlt((bisher) =>
      an ? [...bisher, { treffer: eintrag, betrag: eintrag.buchung.betrag }] : bisher.filter((vorhanden) => vorhanden.treffer.buchung.buchungId !== eintrag.buchung.buchungId),
    )
  }

  function zuordnenSenden() {
    setFehler(null)
    zuordnen.mutate(
      [
        {
          bewegungId: zeile.id,
          version: zeile.version,
          posten: mehrere
            ? gewaehlt.map((eintrag) => ({ buchungId: eintrag.treffer.buchung.buchungId, betrag: eintrag.betrag }))
            : gewaehlt.map((eintrag) => ({ buchungId: eintrag.treffer.buchung.buchungId, betrag: null })),
          zahlungsdatumUebernehmen: anderer && zahlungsdatum,
          merken,
        },
      ],
      { onSuccess: onDone, onError: (error) => setFehler(fehlerVon(error).allgemein) },
    )
  }

  const istGewaehlt = (eintrag: BankBuchungTreffer) => gewaehlt.some((vorhanden) => vorhanden.treffer.buchung.buchungId === eintrag.buchung.buchungId)

  return (
    <Dialog title="Andere Buchung zuordnen" description={zeileBeschreibung(zeile)} size="lg" onClose={onClose}>
      <div className="grid gap-5">
        <form
          className="flex flex-wrap items-end gap-2 max-sm:[&>*]:w-full"
          onSubmit={(event) => {
            event.preventDefault()
            setSuche(text.trim())
          }}
        >
          <div className="min-w-0 flex-1">
            <TextField
              label="Suchen"
              type="search"
              autoComplete="off"
              placeholder="Partner, Belegnummer oder Betrag"
              value={text}
              onChange={(event) => setText(event.target.value)}
              autoFocus
            />
          </div>
          <Button type="submit">Suchen</Button>
        </form>

        {treffer.isPending ? (
          <Loading>Passende Buchungen werden gesucht …</Loading>
        ) : treffer.isError ? (
          <Notice kind="error">{errorText(treffer.error)}</Notice>
        ) : treffer.data.length === 0 ? (
          <p className="text-ink-muted">
            {suche ? 'Keine passende Buchung gefunden.' : 'Keine Buchung kann diese Zeile nehmen.'} Gesucht werden bestätigte Buchungen in dieser Richtung, die noch nicht ganz bezahlt sind.
          </p>
        ) : (
          <fieldset className="grid gap-2">
            <legend className="mb-2 text-[0.9375rem] font-semibold">Gefunden</legend>
            <ul className="max-h-80 divide-y divide-line overflow-y-auto rounded-card border border-line">
              {treffer.data.map((eintrag) => (
                <li key={eintrag.buchung.buchungId} className="px-4 py-3">
                  <CheckField
                    label={
                      <span className="grid gap-1">
                        <PostenZeile posten={eintrag.buchung} mitBetrag={false} />
                        {eintrag.betragGleich ? (
                          <span>
                            <Badge tone="accent">Betrag passt</Badge>
                          </span>
                        ) : null}
                      </span>
                    }
                    checked={istGewaehlt(eintrag)}
                    onChange={(event) => umschalten(eintrag, event.target.checked)}
                  />
                </li>
              ))}
            </ul>
          </fieldset>
        )}

        {mehrere ? (
          <fieldset className="grid gap-3">
            <legend className="mb-2 text-[0.9375rem] font-semibold">Anteil je Buchung</legend>
            {gewaehlt.map((eintrag, index) => (
              <MoneyField
                key={eintrag.treffer.buchung.buchungId}
                label={`${eintrag.treffer.buchung.belegnummer} · ${eintrag.treffer.buchung.partnerName}`}
                hint={`Noch ohne Bankzeile: ${formatEuro(eintrag.treffer.buchung.offen)}; mit dem Vorzeichen der Bankzeile.`}
                value={eintrag.betrag}
                onValueChange={(betrag) => setGewaehlt((bisher) => bisher.map((vorhanden, stelle) => (stelle === index ? { ...vorhanden, betrag } : vorhanden)))}
              />
            ))}
            <p className={passt ? 'text-ink-muted' : 'text-danger'}>
              Zusammen {formatEuro(summe)} von {formatEuro(zeile.betrag)}.
              {passt ? '' : ' Die Anteile müssen zusammen den Betrag der Bankzeile ergeben.'}
            </p>
          </fieldset>
        ) : einzeln ? (
          <p className="text-ink-muted">
            {Math.abs(einzeln.offen) > Math.abs(zeile.betrag)
              ? `Teilzahlung: Die Zeile bezahlt ${formatEuro(Math.abs(zeile.betrag))} von ${formatEuro(Math.abs(einzeln.offen))}, die noch ohne Bankzeile sind; den Rest deckt eine spätere Zahlung.`
              : `Die Zeile bezahlt ${einzeln.belegnummer}.`}
          </p>
        ) : null}

        {anderer ? (
          <CheckField
            label="Zahlungsdatum der Bank übernehmen"
            hint={`Eine gewählte Buchung hat schon ein anderes Zahlungsdatum. Angehakt gilt der ${formatDate(zeile.buchungsdatum)} laut Bank.`}
            checked={zahlungsdatum}
            onChange={(event) => setZahlungsdatum(event.target.checked)}
          />
        ) : null}
        {gewaehlt.length > 0 ? <CheckField label="Regel merken" hint={merkenHinweis} checked={merken} onChange={(event) => setMerken(event.target.checked)} /> : null}
        {fehler ? <Notice kind="error">{fehler}</Notice> : null}

        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          <Button variant="primary" disabled={zuordnen.isPending || gewaehlt.length === 0 || !passt} onClick={zuordnenSenden}>
            {zuordnen.isPending ? 'Wird zugeordnet …' : 'Zuordnen'}
          </Button>
        </DialogActions>
      </div>
    </Dialog>
  )
}

/**
 * „Buchung anlegen …“: the Buchung the server prepared from rules, partner and Vorlagen, with where each value came from
 * and what is missing. Complete, it goes into the Eingang as a Vorschlag, to be confirmed there with its Beleg; the full
 * form is always one step away.
 */
export function NeueBuchungDialog({
  mandantId,
  zeile,
  neueBuchung,
  onDone,
  onFormular,
  onClose,
}: {
  mandantId: string
  zeile: Bankbewegung
  neueBuchung: BankNeueBuchung
  onDone: (zeile: Bankbewegung) => void
  onFormular: () => void
  onClose: () => void
}) {
  const jahr = Number(zeile.buchungsdatum.slice(0, 4))
  const stammdaten = useEchteStammdaten(mandantId, jahr)
  const vorschlag = useVorschlagAusZeile(mandantId)
  const eingabe = neueBuchung.eingabe
  const erste = eingabe.positionen?.[0]
  const art = eingabe.art ?? (zeile.betrag < 0 ? 'Ausgabe' : 'Einnahme')
  const [partnerId, setPartnerId] = useState(eingabe.geschaeftspartnerId ?? '')
  const [kategorieId, setKategorieId] = useState(erste?.kategorieId ?? '')
  const [steuerschluessel, setSteuerschluessel] = useState(erste?.steuerschluessel ?? '')
  const [belegnummer, setBelegnummer] = useState(eingabe.belegnummer ?? '')
  const [merken, setMerken] = useState(false)
  const [fehler, setFehler] = useState<{ feld: Record<string, string>; allgemein: string | null } | null>(null)

  const daten = stammdaten.data
  const kategorien = (daten?.kategorien ?? []).filter((kategorie) => kategorie.art === art)
  const schluessel = (daten?.steuerschluessel ?? []).filter((eintrag) => eintrag.art === art && !eintrag.nurFuerZeile)
  const vollstaendig = partnerId !== '' && kategorieId !== '' && steuerschluessel !== ''
  // What is still missing after the choices made here; a year without rule set stays missing whatever is chosen.
  const nochOffen = [
    partnerId === '' ? 'Geschäftspartner' : null,
    kategorieId === '' ? 'Kategorie' : null,
    steuerschluessel === '' ? 'Steuerschlüssel' : null,
    ...neueBuchung.fehlt.filter((satz) => satz.startsWith('Regelwerk')),
  ].filter((satz): satz is string => satz !== null)

  function senden(event: FormEvent) {
    event.preventDefault()
    setFehler(null)
    vorschlag.mutate(
      {
        id: zeile.id,
        eingabe: {
          version: zeile.version,
          geschaeftspartnerId: partnerId || null,
          kategorieId: kategorieId || null,
          steuerschluessel: steuerschluessel || null,
          belegnummer: belegnummer.trim() || null,
          merken,
        },
      },
      { onSuccess: onDone, onError: (error) => setFehler(fehlerVon(error, ['geschaeftspartnerId', 'kategorieId', 'steuerschluessel', 'belegnummer', 'merken'])) },
    )
  }

  return (
    <Dialog title="Buchung anlegen" description={zeileBeschreibung(zeile)} size="lg" onClose={onClose}>
      <form onSubmit={senden} noValidate className="grid gap-5">
        <p>
          {art} über <Amount value={Math.abs(zeile.betrag)} />, bezahlt am {formatDate(zeile.buchungsdatum)} über die Bank. In den Eingang gelegt, wartet sie dort als Vorschlag auf
          die Bestätigung, gern zusammen mit dem Beleg.
        </p>

        {neueBuchung.herkunft.length > 0 ? (
          <div className="grid gap-1 rounded-control bg-sunken px-3.5 py-3 text-sm">
            <span className="font-semibold">Woher die Werte kommen</span>
            {neueBuchung.herkunft.map((satz) => (
              <span key={satz}>{satz}</span>
            ))}
          </div>
        ) : null}

        {nochOffen.length > 0 ? (
          <Notice kind="warning">
            <span className="block font-semibold">Es fehlt noch:</span>
            {nochOffen.map((satz) => (
              <span key={satz} className="block">
                {satz}
              </span>
            ))}
          </Notice>
        ) : null}

        {stammdaten.isPending ? (
          <Loading>Partner und Kategorien werden geladen …</Loading>
        ) : stammdaten.ohneRegelwerk ? (
          <Notice>Für {jahr} gibt es noch kein Regelwerk mit Steuerschlüsseln. Die Buchung lässt sich erst anlegen, wenn es da ist.</Notice>
        ) : !daten ? (
          <Notice kind="error">{errorText(stammdaten.error, 'Die Stammdaten konnten nicht geladen werden. Bitte die Seite neu laden.')}</Notice>
        ) : (
          <div className="grid items-start gap-4 sm:grid-cols-2">
            <SelectField label="Geschäftspartner" value={partnerId} onChange={(event) => setPartnerId(event.target.value)} error={fehler?.feld['geschaeftspartnerId']}>
              <option value="">Bitte wählen</option>
              {daten.partner.map((partner) => (
                <option key={partner.id} value={partner.id}>
                  {partner.name}
                </option>
              ))}
            </SelectField>
            <SelectField label="Kategorie" value={kategorieId} onChange={(event) => setKategorieId(event.target.value)} error={fehler?.feld['kategorieId']}>
              <option value="">Bitte wählen</option>
              {kategorien.map((kategorie) => (
                <option key={kategorie.id} value={kategorie.id}>
                  {kategorie.name}
                </option>
              ))}
            </SelectField>
            <SelectField
              label="Steuerschlüssel"
              value={steuerschluessel}
              onChange={(event) => setSteuerschluessel(event.target.value)}
              error={fehler?.feld['steuerschluessel']}
            >
              <option value="">Bitte wählen</option>
              {schluessel.map((eintrag) => (
                <option key={eintrag.key} value={eintrag.key}>
                  {eintrag.label}
                </option>
              ))}
            </SelectField>
            <TextField
              label="Belegnummer"
              value={belegnummer}
              onChange={(event) => setBelegnummer(event.target.value)}
              error={fehler?.feld['belegnummer']}
              hint="Die Nummer laut Beleg, sofern bekannt."
              autoComplete="off"
            />
          </div>
        )}

        <CheckField
          label="Regel merken"
          hint="Künftige Zeilen mit derselben IBAN, demselben Namen oder Text schlagen diesen Partner und diese Kategorie vor."
          checked={merken}
          onChange={(event) => setMerken(event.target.checked)}
        />
        {fehler?.feld['merken'] ? <Notice kind="error">{fehler.feld['merken']}</Notice> : null}
        {fehler?.allgemein ? <Notice kind="error">{fehler.allgemein}</Notice> : null}

        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          <Button onClick={onFormular}>Im Formular öffnen</Button>
          <Button type="submit" variant="primary" disabled={vorschlag.isPending || !daten || !vollstaendig}>
            {vorschlag.isPending ? 'Wird angelegt …' : 'In den Eingang legen'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}

type GrundWahl = (typeof grundWahl)[number]['value']

/** Marking a line as no business transaction: private, a transfer between own accounts, or something else, with a note. */
export function KeinGeschaeftsfallDialog({
  mandantId,
  zeile,
  grund,
  onDone,
  onClose,
}: {
  mandantId: string
  zeile: Bankbewegung
  /** The reason a learned rule proposes. */
  grund: KeinGeschaeftsfallGrund | null
  onDone: (zeile: Bankbewegung) => void
  onClose: () => void
}) {
  const markieren = useKeinGeschaeftsfall(mandantId)
  const [wahl, setWahl] = useState<GrundWahl | ''>(grund === 'Privat' || grund === 'Umbuchung' || grund === 'Sonstiges' ? grund : '')
  const [notiz, setNotiz] = useState('')
  const [merken, setMerken] = useState(false)
  const [fehler, setFehler] = useState<{ feld: Record<string, string>; allgemein: string | null } | null>(null)

  function senden(event: FormEvent) {
    event.preventDefault()
    if (wahl === '') {
      setFehler({ feld: { grund: 'Bitte einen Grund wählen: Privat, Umbuchung oder Sonstiges.' }, allgemein: null })
      return
    }
    setFehler(null)
    markieren.mutate(
      { id: zeile.id, eingabe: { version: zeile.version, grund: wahl, notiz: notiz.trim() || null, merken } },
      { onSuccess: onDone, onError: (error) => setFehler(fehlerVon(error, ['grund', 'notiz', 'merken'])) },
    )
  }

  return (
    <Dialog title="Kein Geschäftsfall" description={zeileBeschreibung(zeile)} onClose={onClose}>
      <form onSubmit={senden} noValidate className="grid gap-5">
        <p>Die Zeile bekommt keine Buchung und zählt in keiner Auswertung. Das lässt sich zurücknehmen.</p>
        <ChoiceCards<GrundWahl | ''>
          legend="Grund"
          options={grundWahl}
          value={wahl}
          onChange={setWahl}
          error={fehler?.feld['grund']}
        />
        <TextAreaField
          label="Notiz"
          hint="Optional, etwa wohin das Geld ging."
          value={notiz}
          onChange={(event) => setNotiz(event.target.value)}
          error={fehler?.feld['notiz']}
          rows={2}
        />
        <CheckField
          label="Regel merken"
          hint="Künftige Zeilen mit derselben IBAN, demselben Namen oder Text werden gleich als kein Geschäftsfall vorgeschlagen."
          checked={merken}
          onChange={(event) => setMerken(event.target.checked)}
        />
        {fehler?.feld['merken'] ? <Notice kind="error">{fehler.feld['merken']}</Notice> : null}
        {fehler?.allgemein ? <Notice kind="error">{fehler.allgemein}</Notice> : null}
        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          <Button type="submit" variant="primary" disabled={markieren.isPending}>
            {markieren.isPending ? 'Wird gespeichert …' : 'Speichern'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}

/** „Alle eindeutigen zuordnen“: every open line whose best proposal is clear, as shown, in one step – all or none. */
export function AlleEindeutigenDialog({
  mandantId,
  kontoId,
  onDone,
  onClose,
}: {
  mandantId: string
  kontoId: string
  onDone: (zeilen: Bankbewegung[]) => void
  onClose: () => void
}) {
  const liste = useQuery(bankzeilenQuery(mandantId, kontoId, 'Offen'))
  const zuordnen = useZuordnen(mandantId)
  const [fehler, setFehler] = useState<string | null>(null)
  const eindeutig = (liste.data?.zeilen ?? []).filter((zeile) => zeile.stand === 'Offen' && zeile.vorschlaege[0]?.eindeutig === true)

  function senden() {
    setFehler(null)
    zuordnen.mutate(
      // Exactly the Buchungen shown: the server checks them again after each line, so a second line for the same Buchung refuses the whole step.
      eindeutig.map((zeile) => ({
        bewegungId: zeile.id,
        version: zeile.version,
        posten: (zeile.vorschlaege[0]?.posten ?? []).map((posten) => ({ buchungId: posten.buchungId, betrag: posten.betrag })),
        zahlungsdatumUebernehmen: false,
        merken: false,
      })),
      { onSuccess: onDone, onError: (error) => setFehler(fehlerVon(error).allgemein) },
    )
  }

  return (
    <Dialog
      title="Alle eindeutigen zuordnen"
      description="Jede dieser Zeilen bekommt ihren besten Vorschlag, so wie er hier steht. Entweder alle oder keine; jede lässt sich danach einzeln zurücknehmen."
      size="lg"
      onClose={onClose}
    >
      <div className="grid gap-5">
        {liste.isPending ? (
          <Loading>Die Zeilen werden geladen …</Loading>
        ) : liste.isError ? (
          <Notice kind="error">{errorText(liste.error)}</Notice>
        ) : eindeutig.length === 0 ? (
          <p className="text-ink-muted">Gerade gibt es keine eindeutige Zeile mehr.</p>
        ) : (
          <ul className="max-h-96 divide-y divide-line overflow-y-auto rounded-card border border-line">
            {eindeutig.map((zeile) => (
              <li key={zeile.id} className="grid gap-1 px-4 py-3">
                <div className="flex flex-wrap items-baseline justify-between gap-x-4">
                  <span className="min-w-0 text-sm text-ink-muted tabular-nums">{formatDate(zeile.buchungsdatum)}</span>
                  <Amount value={zeile.betrag} />
                </div>
                <span className="line-clamp-2 [overflow-wrap:anywhere]">{kurzText(zeile)}</span>
                <span className="text-sm text-ink-muted [overflow-wrap:anywhere]">
                  → {(zeile.vorschlaege[0]?.posten ?? []).map((posten) => `${posten.belegnummer} ${posten.partnerName}`).join(', ')}
                </span>
              </li>
            ))}
          </ul>
        )}
        {fehler ? <Notice kind="error">{fehler}</Notice> : null}
        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          <Button variant="primary" disabled={zuordnen.isPending || eindeutig.length === 0} onClick={senden}>
            {zuordnen.isPending ? 'Wird zugeordnet …' : `${formatCount(eindeutig.length, 'Zeile', 'Zeilen')} zuordnen`}
          </Button>
        </DialogActions>
      </div>
    </Dialog>
  )
}
