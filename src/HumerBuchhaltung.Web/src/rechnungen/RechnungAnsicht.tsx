import { Link, useNavigate } from '@tanstack/react-router'
import { Download, ExternalLink, FileText } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { errorText } from '../api/queries.ts'
import { rechnungPdfUrl, useZahlungZuruecknehmen, useZahlung, type RechnungView } from '../api/rechnungen.ts'
import { PdfRahmen } from '../belege/BelegAnzeige.tsx'
import { Button, buttonLook } from '../ui/Button.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { formatDate, formatDateTime } from '../ui/format.ts'
import { Amount, PageHeader, RowTitle } from '../ui/Layout.tsx'
import { useMediaQuery } from '../ui/useMediaQuery.ts'
import { useToast } from '../ui/Toast.tsx'
import { ErinnerungDialog, StornoDialog, UebernahmeZuruecknehmenDialog, ZahlungDialog } from './Aktionen.tsx'
import { Summen } from './Pruefung.tsx'
import { StandBadge } from './RechnungenPage.tsx'
import { positionKurz, provisionRechnung, rechnungTitel, ruecknahmeText, zeitraum } from './texte.ts'

type Offen = 'zahlung' | 'storno' | 'korrektur' | 'erinnerung' | 'uebernahme' | null

/**
 * An issued invoice as it is: its PDF, its state and what happened to it, and the steps that are
 * still possible – payment (and taking it back), a reminder, cancelling or correcting. Nothing on it
 * changes any more. Right after issuing, downloading the PDF is the main action; on an open invoice
 * afterwards it is confirming the payment.
 */
export function RechnungAnsicht({ mandantId, rechnung, geradeAusgestellt }: { mandantId: string; rechnung: RechnungView; geradeAusgestellt: boolean }) {
  const navigate = useNavigate()
  const toast = useToast()
  const [offen, setOffen] = useState<Offen>(null)
  const zuruecknehmen = useZahlungZuruecknehmen(mandantId)
  const zahlung = useZahlung(mandantId)
  const pdfImRahmen = useMediaQuery('(min-width: 48rem) and (pointer: fine)')

  const istRechnung = rechnung.art === 'Rechnung'
  const offenZuZahlen = istRechnung && rechnung.status === 'Ausgestellt'
  const stornierbar = istRechnung && (rechnung.status === 'Ausgestellt' || rechnung.status === 'Bezahlt')
  // A Stornorechnung is „paid“ when the money of a paid invoice went back; the server says when that is still to confirm.
  const rueckzahlungOffen = rechnung.art === 'Stornorechnung' && rechnung.rueckzahlungMoeglich
  const titel = rechnungTitel(rechnung)
  const pdfName = `${titel}.pdf`
  const ohnePdf = !rechnung.hatPdf
  const zuruecknehmbareUebernahme = rechnung.uebernommen && rechnung.status !== 'Storniert'

  const herunterladen = (variant: 'primary' | 'secondary') => (
    <a href={rechnungPdfUrl(mandantId, rechnung.id, { download: true })} download className={buttonLook({ variant })}>
      <Download aria-hidden="true" className="size-4" />
      PDF herunterladen
    </a>
  )
  const zahlungKnopf = (variant: 'primary' | 'secondary') => (
    <Button id="rechnung-zahlung" variant={variant} onClick={() => setOffen('zahlung')}>
      {rechnung.art === 'Stornorechnung' ? 'Zurückgezahlt am …' : 'Bezahlt am …'}
    </Button>
  )
  // One main action: the PDF right after issuing and once nothing is open, else the payment.
  const zahlungZuerst = (offenZuZahlen || rueckzahlungOffen) && !geradeAusgestellt

  function zahlungZuruecknehmen() {
    const vorher = { bezahltAm: rechnung.bezahltAm, weg: rechnung.zahlungsweg }
    zuruecknehmen.mutate(
      { id: rechnung.id, version: rechnung.version },
      {
        onSuccess: (zurueck) => {
          // The button that had the focus is gone; the payment can be confirmed again from here.
          window.setTimeout(() => document.getElementById('rechnung-zahlung')?.focus(), 0)
          toast({
            text: 'Zahlung zurückgenommen; die Rechnung ist wieder offen.',
            undo: vorher.bezahltAm
              ? () =>
                  zahlung.mutate(
                    {
                      id: zurueck.id,
                      eingabe: {
                        bezahltAm: vorher.bezahltAm ?? '',
                        zahlungsweg: vorher.weg ?? 'Bank',
                        version: zurueck.version,
                      },
                    },
                    {
                      onError: (error) =>
                        toast({
                          text: errorText(error, 'Die Zahlung ließ sich nicht wieder bestätigen.'),
                        }),
                    },
                  )
              : undefined,
          })
        },
        onError: (error) =>
          toast({
            text: errorText(error, 'Die Zahlung ließ sich nicht zurücknehmen.'),
          }),
      },
    )
  }

  return (
    <>
      <PageHeader
        title={titel}
        lead={
          <span className="inline-flex flex-wrap items-center gap-x-3 gap-y-1">
            <StandBadge rechnung={rechnung} />
            <span>
              an {rechnung.empfaenger.name ?? '–'}
              {rechnung.rechnungsdatum ? ` · vom ${formatDate(rechnung.rechnungsdatum)}` : ''}
            </span>
          </span>
        }
        actions={
          zahlungZuerst ? (
            <>
              {ohnePdf ? null : herunterladen('secondary')}
              {zahlungKnopf('primary')}
            </>
          ) : ohnePdf ? undefined : (
            herunterladen('primary')
          )
        }
      />

      {geradeAusgestellt ? (
        <Notice kind="success" className="mt-6">
          {rechnung.art === 'Stornorechnung'
            ? `Stornorechnung ${rechnung.nummer ?? ''} ist ausgestellt, als Storno der Einnahme gebucht und das PDF ist abgelegt.`
            : `Rechnung ${rechnung.nummer ?? ''} ist ausgestellt, als Einnahme gebucht und das PDF ist abgelegt.`}{' '}
          Jetzt das PDF herunterladen und an {rechnung.empfaenger.name ?? 'den Kunden'} schicken.
        </Notice>
      ) : null}

      {rueckzahlungOffen ? (
        <Notice kind="warning" className="mt-4">
          Die aufgehobene Rechnung {rechnung.stornoVon?.nummer ?? ''} war schon bezahlt. Geht das Geld an den Kunden zurück, hier „Zurückgezahlt am …“ mit dem
          Tag der Rückzahlung bestätigen. Gilt es für eine korrigierte Rechnung mit gleichem Betrag, beim Ausstellen der Korrektur „Zahlung übertragen“ wählen –
          dann ist hier nichts zu tun.
        </Notice>
      ) : null}

      {rechnung.nachtragIn ? (
        <Notice className="mt-4">
          Die Zahlung liegt im schon gemeldeten {rechnung.nachtragIn} und zählt dort, ist in dessen Meldung aber nicht enthalten. Die UVA zeigt den Unterschied;
          gemeldet wird er mit einer Berichtigung:{' '}
          <Link to="/m/$mandantId/uva" params={{ mandantId }}>
            zur UVA
          </Link>
          .
        </Notice>
      ) : null}

      <div className="mt-8 grid items-start gap-8 lg:grid-cols-[minmax(0,3fr)_minmax(0,2fr)]">
        {ohnePdf ? (
          <Notice>
            Zu dieser Rechnung ist kein PDF abgelegt. Es lässt sich bei ihrer Buchung als Beleg ablegen
            {rechnung.buchungId ? (
              <>
                {': '}
                <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: rechnung.buchungId }}>
                  Buchung ansehen
                </Link>
              </>
            ) : null}
            .
          </Notice>
        ) : (
          <div className="grid min-w-0 gap-3">
            <div className="flex flex-wrap gap-2">
              <a href={rechnungPdfUrl(mandantId, rechnung.id)} target="_blank" rel="noopener" className={buttonLook({ size: 'sm' })}>
                <ExternalLink aria-hidden="true" className="size-4" />
                In neuem Tab öffnen
              </a>
            </div>
            {pdfImRahmen ? (
              <PdfRahmen url={rechnungPdfUrl(mandantId, rechnung.id)} name={pdfName} hoehe="h-[min(85dvh,60rem)]" />
            ) : (
              <a
                href={rechnungPdfUrl(mandantId, rechnung.id)}
                target="_blank"
                rel="noopener"
                className="flex items-center gap-3 rounded-card border border-line bg-surface px-4 py-4 text-ink no-underline hover:bg-sunken"
              >
                <FileText aria-hidden="true" className="size-8 shrink-0 text-accent" />
                <span className="grid min-w-0">
                  <span className="truncate font-semibold">{pdfName}</span>
                  <span className="text-sm text-ink-muted">PDF in neuem Tab öffnen</span>
                </span>
              </a>
            )}
          </div>
        )}

        <div className="grid gap-6">
          <section aria-labelledby="rechnung-stand" className="grid gap-3">
            <h2 id="rechnung-stand">Stand und Verlauf</h2>
            <dl className="grid grid-cols-[auto_minmax(0,1fr)] gap-x-5 gap-y-2">
              {rechnung.uebernommen ? (
                <Zeile label="Herkunft">
                  Außerhalb geschrieben und übernommen
                  {rechnung.ausgestelltAm ? ` am ${formatDate(rechnung.ausgestelltAm)}` : ''}
                </Zeile>
              ) : rechnung.ausgestelltAm ? (
                <Zeile label="Ausgestellt">
                  {formatDateTime(rechnung.ausgestelltAm)}
                  {rechnung.ausgestelltVon ? ` von ${rechnung.ausgestelltVon}` : ''}
                </Zeile>
              ) : null}
              <Zeile label="Leistung">{zeitraum(rechnung.leistungVon, rechnung.leistungBis)}</Zeile>
              {rechnung.faelligAm && istRechnung ? <Zeile label="Zahlbar bis">{formatDate(rechnung.faelligAm)}</Zeile> : null}
              {rechnung.zahlungUebertragenAuf ? (
                <Zeile label="Zahlung">
                  am {formatDate(rechnung.bezahltAm ?? '')} übertragen auf{' '}
                  <Link
                    to="/m/$mandantId/rechnungen/$rechnungId"
                    params={{ mandantId, rechnungId: rechnung.zahlungUebertragenAuf.id }}
                    search={(vorher) => ({ jahr: vorher.jahr })}
                  >
                    Rechnung {rechnung.zahlungUebertragenAuf.nummer}
                  </Link>{' '}
                  – kein Geld zurückgezahlt
                </Zeile>
              ) : rechnung.zahlungUebertragenVon ? (
                <Zeile label="Bezahlt">
                  {formatDate(rechnung.bezahltAm ?? '')} · Zahlung von{' '}
                  <Link
                    to="/m/$mandantId/rechnungen/$rechnungId"
                    params={{ mandantId, rechnungId: rechnung.zahlungUebertragenVon.id }}
                    search={(vorher) => ({ jahr: vorher.jahr })}
                  >
                    Rechnung {rechnung.zahlungUebertragenVon.nummer}
                  </Link>{' '}
                  übertragen
                </Zeile>
              ) : rechnung.bezahltAm ? (
                <Zeile label={rechnung.art === 'Stornorechnung' ? 'Zurückgezahlt' : 'Bezahlt'}>
                  {formatDate(rechnung.bezahltAm)}
                  {rechnung.zahlungsweg ? ` · ${rechnung.zahlungsweg === 'Bar' ? 'bar' : 'Bank'}` : ''}
                </Zeile>
              ) : null}
              {rechnung.letzteErinnerungAm ? <Zeile label="Erinnert">zuletzt am {formatDate(rechnung.letzteErinnerungAm)}</Zeile> : null}
              {rechnung.stornoVon ? (
                <Zeile label="Hebt auf">
                  <Link
                    to="/m/$mandantId/rechnungen/$rechnungId"
                    params={{ mandantId, rechnungId: rechnung.stornoVon.id }}
                    search={(vorher) => ({ jahr: vorher.jahr })}
                  >
                    Rechnung {rechnung.stornoVon.nummer}
                  </Link>
                </Zeile>
              ) : null}
              {rechnung.storniertDurch ? (
                <Zeile label="Storniert durch">
                  <Link
                    to="/m/$mandantId/rechnungen/$rechnungId"
                    params={{
                      mandantId,
                      rechnungId: rechnung.storniertDurch.id,
                    }}
                    search={(vorher) => ({ jahr: vorher.jahr })}
                  >
                    Stornorechnung {rechnung.storniertDurch.nummer}
                  </Link>
                  {rechnung.storniertDurch.rechnungsdatum ? ` vom ${formatDate(rechnung.storniertDurch.rechnungsdatum)}` : ''}
                </Zeile>
              ) : null}
              {rechnung.korrekturVon ? (
                <Zeile label="Korrektur zu">
                  <Link
                    to="/m/$mandantId/rechnungen/$rechnungId"
                    params={{ mandantId, rechnungId: rechnung.korrekturVon.id }}
                    search={(vorher) => ({ jahr: vorher.jahr })}
                  >
                    Rechnung {rechnung.korrekturVon.nummer}
                  </Link>
                </Zeile>
              ) : null}
              {rechnung.buchungId ? (
                <Zeile label="Buchhaltung">
                  <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: rechnung.buchungId }}>
                    Buchung ansehen
                  </Link>
                </Zeile>
              ) : null}
            </dl>
          </section>

          <section aria-labelledby="rechnung-positionen" className="grid gap-3">
            <h2 id="rechnung-positionen">Positionen</h2>
            <ul className="divide-y divide-line rounded-card border border-line bg-surface">
              {rechnung.positionen.map((position) => (
                <li key={position.nr} className="flex flex-wrap items-start justify-between gap-x-4 gap-y-1 px-4 py-3">
                  <RowTitle
                    title={positionKurz(position) || `Position ${position.nr}`}
                    sub={provisionRechnung(position) ?? position.kategorieName ?? undefined}
                  />
                  <Amount value={position.netto} />
                </li>
              ))}
            </ul>
            {rechnung.auftragsangabenDrucken === false && rechnung.positionen.some((position) => position.vermittlungsfallId) ? (
              <p className="text-sm text-ink-muted">
                Auftragssumme und Provisionssatz stehen nicht auf der Rechnung; hier sind sie nur zur eigenen Information.
              </p>
            ) : null}
            <Summen rechnung={rechnung} />
          </section>

          <section aria-labelledby="rechnung-schritte" className="grid gap-3">
            <h2 id="rechnung-schritte">Nächste Schritte</h2>
            <div className="grid gap-4">
              {(offenZuZahlen || rueckzahlungOffen) && !zahlungZuerst ? (
                <Schritt
                  erklaerung={
                    rechnung.art === 'Stornorechnung'
                      ? 'Ist das Geld an den Kunden zurückgegangen, hier den Tag bestätigen.'
                      : 'Ist das Geld da, den Tag bestätigen; die Einnahme zählt dann an diesem Tag.'
                  }
                >
                  {zahlungZuerst ? null : zahlungKnopf('secondary')}
                </Schritt>
              ) : null}
              {rechnung.status === 'Bezahlt' ? (
                <Schritt
                  erklaerung={ruecknahmeText(rechnung)}
                >
                  {rechnung.zahlungZuruecknehmbar ? (
                    <Button onClick={zahlungZuruecknehmen} disabled={zuruecknehmen.isPending}>
                      Zahlung zurücknehmen
                    </Button>
                  ) : null}
                </Schritt>
              ) : null}
              {offenZuZahlen ? (
                <Schritt
                  erklaerung={
                    rechnung.letzteErinnerungAm
                      ? `Zuletzt erinnert am ${formatDate(rechnung.letzteErinnerungAm)}. Ein freundliches PDF mit den offenen Rechnungen dieses Kunden.`
                      : 'Ein freundliches PDF mit den offenen Rechnungen dieses Kunden, ohne Mahngebühren.'
                  }
                >
                  <Button onClick={() => setOffen('erinnerung')}>Zahlungserinnerung …</Button>
                </Schritt>
              ) : null}
              {stornierbar ? (
                <>
                  <Schritt erklaerung="Stornieren: Eine Stornorechnung hebt die Rechnung ganz auf, etwa wenn der Auftrag entfällt.">
                    <Button onClick={() => setOffen('storno')}>Stornieren …</Button>
                  </Schritt>
                  <Schritt erklaerung="Korrigieren: storniert die Rechnung und legt gleich einen neuen Entwurf mit ihren Angaben an, etwa für einen falschen Betrag.">
                    <Button onClick={() => setOffen('korrektur')}>Korrigieren …</Button>
                  </Schritt>
                </>
              ) : null}
              {zuruecknehmbareUebernahme ? (
                <Schritt erklaerung="Irrtümlich übernommen? Die Übernahme lässt sich zurücknehmen, solange im Jahr keine Rechnung nach ihr ausgestellt und ihre Buchung nicht gemeldet ist.">
                  <Button onClick={() => setOffen('uebernahme')}>Übernahme zurücknehmen …</Button>
                </Schritt>
              ) : null}
              {rechnung.status === 'Storniert' ? <p className="text-ink-muted">Diese Rechnung ist storniert; mit ihr geschieht nichts mehr.</p> : null}
            </div>
          </section>
        </div>
      </div>

      {offen === 'zahlung' ? (
        <ZahlungDialog
          mandantId={mandantId}
          rechnung={rechnung}
          onClose={() => setOffen(null)}
          onBestaetigt={(bezahlt) => {
            setOffen(null)
            toast({
              text: `${bezahlt.art === 'Stornorechnung' ? 'Rückzahlung' : 'Zahlung'} am ${formatDate(bezahlt.bezahltAm ?? '')} bestätigt.`,
              undo: bezahlt.zahlungZuruecknehmbar
                ? () =>
                    zuruecknehmen.mutate(
                      { id: bezahlt.id, version: bezahlt.version },
                      {
                        onError: (error) =>
                          toast({
                            text: errorText(error, 'Die Zahlung ließ sich nicht zurücknehmen.'),
                          }),
                      },
                    )
                : undefined,
            })
          }}
        />
      ) : null}

      {offen === 'storno' || offen === 'korrektur' ? (
        <StornoDialog
          mandantId={mandantId}
          rechnung={rechnung}
          korrektur={offen === 'korrektur'}
          onClose={() => setOffen(null)}
          onErledigt={(ergebnis) => {
            setOffen(null)
            toast({
              text: `Stornorechnung ${ergebnis.stornorechnung.nummer} ausgestellt.${
                ergebnis.korrektur
                  ? ergebnis.rueckzahlungOffen
                    ? ' Der neue Entwurf ist offen; beim Ausstellen fragt er, ob die Zahlung übertragen wird.'
                    : ' Der neue Entwurf ist offen.'
                  : ergebnis.rueckzahlungOffen
                    ? ' Die Rechnung war bezahlt: Die Stornorechnung sagt, was jetzt zu tun ist.'
                    : ''
              }`,
            })
            const ziel = ergebnis.korrektur ?? ergebnis.stornorechnung
            void navigate({
              to: '/m/$mandantId/rechnungen/$rechnungId',
              params: { mandantId, rechnungId: ziel.id },
              search: (vorher) => ({
                jahr: vorher.jahr,
                ausgestellt: ergebnis.korrektur ? undefined : true,
              }),
            })
          }}
        />
      ) : null}

      {offen === 'uebernahme' ? (
        <UebernahmeZuruecknehmenDialog
          mandantId={mandantId}
          rechnung={rechnung}
          onClose={() => setOffen(null)}
          onErledigt={() => {
            setOffen(null)
            toast({ text: `Übernahme der Rechnung ${rechnung.nummer ?? ''} zurückgenommen.` })
            void navigate({ to: '/m/$mandantId/rechnungen', params: { mandantId }, search: (vorher) => ({ jahr: vorher.jahr }) })
          }}
        />
      ) : null}

      {offen === 'erinnerung' ? (
        <ErinnerungDialog
          mandantId={mandantId}
          rechnung={rechnung}
          onClose={() => setOffen(null)}
          onErstellt={(datei) => {
            setOffen(null)
            toast({
              text: `Zahlungserinnerung „${datei}“ heruntergeladen; der Tag ist bei den Rechnungen vermerkt.`,
            })
          }}
        />
      ) : null}
    </>
  )
}

function Zeile({ label, children }: { label: string; children: ReactNode }) {
  return (
    <>
      <dt className="text-ink-muted">{label}</dt>
      <dd className="[overflow-wrap:anywhere]">{children}</dd>
    </>
  )
}

/** A step with the one sentence that says what it does. */
function Schritt({ erklaerung, children }: { erklaerung: string; children?: ReactNode }) {
  return (
    <div className="grid gap-2">
      <p className="text-ink-muted">{erklaerung}</p>
      {children ? <div className="max-sm:[&>button]:w-full">{children}</div> : null}
    </div>
  )
}
