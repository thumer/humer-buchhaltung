import type { Herkunft } from '../../api/buchungen.ts'

/**
 * Where a Buchung came from, as a person says it. The list shows the short form beside the Buchung,
 * the opened Buchung the sentence. One place, so that both use the same words.
 */
export const buchungHerkunft: Record<Herkunft, { kurz: string; satz: string }> = {
  Manuell: { kurz: 'von Hand', satz: 'Von Hand erfasst.' },
  Bank: { kurz: 'aus Bankzeile', satz: 'Aus einer Bankzeile entstanden.' },
  Upload: { kurz: 'aus Beleg', satz: 'Aus einem hochgeladenen Beleg gebucht.' },
  Foto: { kurz: 'aus Beleg', satz: 'Aus einem fotografierten Beleg gebucht.' },
  Email: { kurz: 'aus E-Mail', satz: 'Aus einem Beleg gebucht, der per E-Mail kam.' },
  Erkennung: { kurz: 'aus Beleg', satz: 'Aus einem Beleg gebucht, den die Belegerkennung vorbereitet hat.' },
  Uebernahme: { kurz: 'Übernahme', satz: 'Aus den bisherigen Aufzeichnungen übernommen.' },
  Erzeugt: { kurz: 'von der Anwendung', satz: 'Von der Anwendung erstellt, etwa aus einer Rechnung oder einer Übertragung zum Jahresende.' },
  Assistent: { kurz: 'Assistent', satz: 'Vom Assistenten vorgeschlagen und von einer Person bestätigt.' },
}
