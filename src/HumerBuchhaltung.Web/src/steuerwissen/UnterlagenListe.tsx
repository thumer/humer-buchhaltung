import { useQuery } from '@tanstack/react-query'
import { useState, type ReactNode } from 'react'
import { errorText } from '../api/queries.ts'
import {
  datenAus,
  unterlagenKeys,
  unterlagenQuery,
  useUnterlageAendern,
  useUnterlageVorbereiten,
  wartetAuf,
  type UnterlagenOrt,
  type UnterlageView,
} from '../api/unterlagen.ts'
import { buttonLook, TextButton } from '../ui/Button.tsx'
import { Badge, Loading, Notice } from '../ui/Feedback.tsx'
import { formatCount, formatDate } from '../ui/format.ts'
import { Row, RowList, RowTitle } from '../ui/Layout.tsx'
import { Menu, MenuItem, MenuSeparator } from '../ui/Menu.tsx'
import { useToast } from '../ui/Toast.tsx'
import { UnterlageDialog, type UnterlageDialogModus } from './UnterlageDialog.tsx'
import { geloeschtText, UnterlageLoeschenDialog } from './UnterlageLoeschen.tsx'
import { hinweisDauertLaenger, hinweisErkannt, hinweisErkennungDauertLaenger, jahreText, suchstand, unterlageArten } from './texte.ts'
import { useNachfrageFrist } from './useNachfrageFrist.ts'

/**
 * The Unterlagen of a place for a year, the newest first. Earlier versions and switched-off ones are hidden until asked
 * for. With `bearbeitbar` every row offers its steps: change data, new version, switch off or on, prepare again, and – set
 * apart, after a confirmation – delete for good with all versions. `link`
 * says where a row opens its sections word for word.
 */
export function UnterlagenListe({
  ort,
  jahr,
  bearbeitbar,
  link,
  leer,
}: {
  ort: UnterlagenOrt
  jahr: number
  bearbeitbar: boolean
  link: (unterlage: UnterlageView) => ReactNode
  leer: ReactNode
}) {
  const [alleJahre, setAlleJahre] = useState(false)
  const [fruehere, setFruehere] = useState(false)
  const liste = useQuery(unterlagenQuery(ort, alleJahre ? null : jahr))
  const warten = wartetAuf(liste.data)
  const dauertLaenger = useNachfrageFrist(unterlagenKeys.liste(ort, alleJahre ? null : jahr), warten)
  const [dialog, setDialog] = useState<UnterlageDialogModus | null>(null)
  const [loeschen, setLoeschen] = useState<UnterlageView | null>(null)
  const [fehler, setFehler] = useState<string | null>(null)
  const aendern = useUnterlageAendern(ort)
  const vorbereiten = useUnterlageVorbereiten(ort)
  const toast = useToast()

  if (liste.isPending) return <Loading />
  if (liste.isError) return <Notice kind="error">{errorText(liste.error)}</Notice>

  const sichtbar = liste.data.filter((unterlage) => fruehere || unterlage.durchsuchbar)
  const verborgen = liste.data.length - sichtbar.length

  function schalten(unterlage: UnterlageView) {
    setFehler(null)
    aendern.mutate(
      { id: unterlage.id, aenderung: { ...datenAus(unterlage), aktiv: !unterlage.aktiv, version: unterlage.version } },
      {
        onSuccess: () => toast({ text: unterlage.aktiv ? 'Ausgeschaltet; sie wird nicht mehr durchsucht.' : 'Eingeschaltet; sie wird wieder durchsucht.' }),
        onError: (error) => setFehler(errorText(error, 'Das ließ sich nicht ändern.')),
      },
    )
  }

  function neuVorbereiten(unterlage: UnterlageView) {
    setFehler(null)
    vorbereiten.mutate(unterlage.id, {
      onSuccess: () => toast({ text: 'Die Vorbereitung läuft.' }),
      onError: (error) => setFehler(errorText(error, 'Die Vorbereitung ließ sich nicht starten.')),
    })
  }

  return (
    <div className="grid gap-3">
      {fehler ? <Notice kind="error">{fehler}</Notice> : null}
      {dauertLaenger ? <Notice kind="info">{warten === 'texterkennung' ? hinweisErkennungDauertLaenger : hinweisDauertLaenger}</Notice> : null}
      {sichtbar.length === 0 ? (
        <p className="text-sm text-ink-muted">
          {liste.data.length === 0 ? leer : 'Keine wird durchsucht: Alle sind ausgeschaltet oder durch eine neuere Fassung ersetzt.'}
        </p>
      ) : (
        <RowList>
          {sichtbar.map((unterlage) => {
            const stand = suchstand(unterlage)
            return (
              <Row key={unterlage.id}>
                <RowTitle
                  title={link(unterlage)}
                  sub={
                    <>
                      {unterlageArten[unterlage.art]} · {jahreText(unterlage)} · {unterlage.herausgeber} · Stand {formatDate(unterlage.stand)}
                      {unterlage.texterkennung === 'Erkannt' || unterlage.texterkennung == null
                        ? ` · ${formatCount(unterlage.abschnitte, 'Abschnitt', 'Abschnitte')}`
                        : ' · gescannt'}
                      {unterlage.texterkennung === 'Erkannt' ? <span title={hinweisErkannt}> · Text automatisch erkannt</span> : null}
                    </>
                  }
                />
                <span className="flex flex-wrap items-center gap-2">
                  <span title={stand.erklaerung}>
                    <Badge tone={stand.tone}>{stand.text}</Badge>
                  </span>
                  {bearbeitbar && !unterlage.ersetztDurchId ? (
                    <Menu
                      trigger="Schritte"
                      label={`Schritte für „${unterlage.titel}“`}
                      align="end"
                      triggerClassName={buttonLook({ size: 'sm' })}
                    >
                      <MenuItem onSelect={() => setDialog({ modus: 'ersetzen', alte: unterlage })}>Neue Fassung …</MenuItem>
                      <MenuItem onSelect={() => setDialog({ modus: 'aendern', unterlage })}>Angaben ändern …</MenuItem>
                      <MenuItem onSelect={() => schalten(unterlage)}>{unterlage.aktiv ? 'Ausschalten' : 'Einschalten'}</MenuItem>
                      {unterlage.aktiv && !(unterlage.vorbereitung === 'Bereit' && unterlage.eingebettet) ? (
                        <MenuItem onSelect={() => neuVorbereiten(unterlage)}>Neu vorbereiten</MenuItem>
                      ) : null}
                      <MenuSeparator />
                      <MenuItem onSelect={() => setLoeschen(unterlage)}>Endgültig löschen …</MenuItem>
                    </Menu>
                  ) : null}
                </span>
              </Row>
            )
          })}
        </RowList>
      )}
      <div className="flex flex-wrap gap-x-6 gap-y-1">
        <TextButton onClick={() => setAlleJahre(!alleJahre)}>{alleJahre ? `Nur ${jahr} zeigen` : 'Alle Jahre zeigen'}</TextButton>
        {verborgen > 0 || fruehere ? (
          <TextButton onClick={() => setFruehere(!fruehere)}>
            {fruehere ? 'Nur durchsuchte Fassungen zeigen' : `Frühere und ausgeschaltete zeigen (${verborgen})`}
          </TextButton>
        ) : null}
      </div>
      {dialog ? (
        <UnterlageDialog
          ort={ort}
          auftrag={dialog}
          jahrVorgabe={jahr}
          onClose={() => setDialog(null)}
          onGespeichert={(_, text) => {
            setDialog(null)
            toast({ text })
          }}
        />
      ) : null}
      {loeschen ? (
        <UnterlageLoeschenDialog
          ort={ort}
          unterlage={loeschen}
          onClose={() => setLoeschen(null)}
          onGeloescht={(loeschung) => {
            setLoeschen(null)
            toast({ text: geloeschtText(loeschung) })
          }}
        />
      ) : null}
    </div>
  )
}
