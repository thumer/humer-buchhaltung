import { getRouteApi } from '@tanstack/react-router'

// Typed access to the parameters of the work pages of a Mandant (route definitions: src/app/router.tsx).
// Example: `prototypRoutes.uva.useSearch().zeitraum`, `prototypRoutes.buchung.useParams().buchungId`.
// Mandant and year come as everywhere from useMandantId() and useJahr().

export const prototypRoutes = {
  eingang: getRouteApi('/m/$mandantId/eingang'),
  buchungen: getRouteApi('/m/$mandantId/buchungen'),
  buchungNeu: getRouteApi('/m/$mandantId/buchungen/neu'),
  buchung: getRouteApi('/m/$mandantId/buchungen/$buchungId'),
  belege: getRouteApi('/m/$mandantId/belege'),
  anlagen: getRouteApi('/m/$mandantId/anlagen'),
  uva: getRouteApi('/m/$mandantId/uva'),
}
