import { addDays, fehlendeBuchungen, inZeitraum } from '../../calc.ts'
import type { Buchung, Eingangsvorgang, FehlendeBuchung, Meldezeitraum, Vorlage } from '../../model.ts'

/** How many of the Buchungen the Vorlagen expect in a period are there already. */
export interface QuartalStand {
  erwartet: number
  /** Booked, or waiting in the Eingang. */
  da: number
  /** Expected but neither booked nor in the Eingang, also those whose month has not ended yet. */
  ausstehend: FehlendeBuchung[]
}

/**
 * Counts with calc.fehlendeBuchungen only: asked as of a day long after the period, every
 * period of the year counts as due. Without any Buchung it lists everything expected; with the
 * Buchungen and the Eingang it lists what is still outstanding. Interim until OffenePunkte
 * carries this figure itself (see the report of the start page).
 */
export function quartalStand(
  zeitraum: Meldezeitraum,
  vorlagen: readonly Vorlage[],
  buchungen: readonly Buchung[],
  eingang: readonly Eingangsvorgang[],
): QuartalStand {
  const spaeter = addDays(zeitraum.bis, 400)
  const imQuartal = (fehlend: FehlendeBuchung) => inZeitraum(fehlend.von, zeitraum.von, zeitraum.bis) && inZeitraum(fehlend.bis, zeitraum.von, zeitraum.bis)
  const erwartet = fehlendeBuchungen(vorlagen, [], [], zeitraum.jahr, spaeter).filter(imQuartal)
  const ausstehend = fehlendeBuchungen(vorlagen, buchungen, eingang, zeitraum.jahr, spaeter).filter(imQuartal)
  return { erwartet: erwartet.length, da: erwartet.length - ausstehend.length, ausstehend }
}
