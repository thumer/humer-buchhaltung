import { getRouteApi } from '@tanstack/react-router'

// Typed access to the parameters of the prototype pages (route definitions: src/app/router.tsx).
// Example: `prototypRoutes.uva.useSearch().zeitraum`, `prototypRoutes.buchung.useParams().buchungId`.
// Mandant and year come as everywhere from useMandantId() and useJahr().

export const prototypRoutes = {
  eingang: getRouteApi('/m/$mandantId/_prototyp/eingang'),
  buchungen: getRouteApi('/m/$mandantId/_prototyp/buchungen'),
  buchungNeu: getRouteApi('/m/$mandantId/_prototyp/buchungen/neu'),
  buchung: getRouteApi('/m/$mandantId/_prototyp/buchungen/$buchungId'),
  belege: getRouteApi('/m/$mandantId/_prototyp/belege'),
  anlagen: getRouteApi('/m/$mandantId/_prototyp/anlagen'),
  uva: getRouteApi('/m/$mandantId/_prototyp/uva'),
}
