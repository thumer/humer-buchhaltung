import type { QueryClient } from '@tanstack/react-query'
import {
  createRootRouteWithContext,
  createRoute,
  createRouter,
  notFound,
  redirect,
  retainSearchParams,
} from '@tanstack/react-router'
import type { CurrentUser } from '../api/auth.ts'
import { ownMandantenQuery } from '../api/queries.ts'
import { EinnahmenAusgabenPage } from '../auswertung/EinnahmenAusgabenPage.tsx'
import { EigenverbrauchPage } from '../eigenverbrauch/EigenverbrauchPage.tsx'
import { FahrtenPage } from '../fahrten/FahrtenPage.tsx'
import { ExportPage } from '../export/ExportPage.tsx'
import { AccountPage } from '../pages/AccountPage.tsx'
import { AdminAuditPage, MandantAuditPage } from '../pages/AuditPages.tsx'
import { BackupPage } from '../pages/BackupPage.tsx'
import { GalleryPage } from '../pages/GalleryPage.tsx'
import { MandantChooserPage, MandantLayout } from '../pages/MandantPages.tsx'
import { MandantenAdminPage } from '../pages/MandantenAdminPage.tsx'
import { StammdatenPage, stammdatenSections } from '../pages/StammdatenPage.tsx'
import { UsersPage } from '../pages/UsersPage.tsx'
import { AnlagenPage } from '../prototype/pages/AnlagenPage.tsx'
import { BelegAufnehmenPage } from '../prototype/pages/BelegAufnehmenPage.tsx'
import { BelegpruefungPage } from '../prototype/pages/BelegpruefungPage.tsx'
import { BuchungenPage } from '../prototype/pages/BuchungenPage.tsx'
import { BuchungFormPage } from '../prototype/pages/BuchungFormPage.tsx'
import { EingangPage } from '../prototype/pages/EingangPage.tsx'
import { UvaPage } from '../prototype/pages/UvaPage.tsx'
import { MandantStart, PrototypeGate } from '../prototype/PrototypeGate.tsx'
import { UebernahmePage } from '../uebernahme/UebernahmePage.tsx'
import {
  validateAnlagenSuche,
  validateBelegSuche,
  validateBuchungenSuche,
  validateBuchungNeuSuche,
  validateEingangSuche,
  validateUvaSuche,
} from '../prototype/search.ts'
import { AppShell, ErrorPage, NotFoundPage } from './AppShell.tsx'
import { lastMandant, parseJahr } from './mandantContext.ts'

/** What every page can rely on: who is signed in, and the cache of server data. */
export interface RouterContext {
  user: CurrentUser
  queryClient: QueryClient
}

const rootRoute = createRootRouteWithContext<RouterContext>()({
  component: AppShell,
  notFoundComponent: NotFoundPage,
  errorComponent: ErrorPage,
})

// The start address leads to where the person most likely wants to work.
const indexRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: '/',
  beforeLoad: async ({ context }) => {
    const own = await context.queryClient.ensureQueryData(ownMandantenQuery)
    const last = lastMandant()
    const target = own.find((mandant) => mandant.id === last) ?? (own.length === 1 ? own[0] : undefined)
    throw target
      ? redirect({ to: '/m/$mandantId', params: { mandantId: target.id }, replace: true })
      : redirect({ to: '/mandanten', replace: true })
  },
})

const chooserRoute = createRoute({ getParentRoute: () => rootRoute, path: 'mandanten', component: MandantChooserPage })

const mandantRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: 'm/$mandantId',
  // An unknown year is set to undefined rather than left out: left out, the raw value from the
  // address would still reach the pages below.
  validateSearch: (search: Record<string, unknown>): { jahr?: number } => ({ jahr: parseJahr(search['jahr']) }),
  // The chosen year stays while moving between pages of a Mandant.
  search: { middlewares: [retainSearchParams(['jahr'])] },
  component: MandantLayout,
})

const mandantHomeRoute = createRoute({ getParentRoute: () => mandantRoute, path: '/', component: MandantStart })
const mandantAuditRoute = createRoute({ getParentRoute: () => mandantRoute, path: 'protokoll', component: MandantAuditPage })

// The clickable prototype (docs/UMSETZUNGSPLAN.md, section 5): only in demo mode, otherwise these
// addresses answer like unknown ones. Each page lives in src/prototype/pages.
const prototypRoute = createRoute({ getParentRoute: () => mandantRoute, id: '_prototyp', component: PrototypeGate })

const prototypPages = [
  createRoute({ getParentRoute: () => prototypRoute, path: 'eingang', validateSearch: validateEingangSuche, component: EingangPage }),
  createRoute({ getParentRoute: () => prototypRoute, path: 'buchungen', validateSearch: validateBuchungenSuche, component: BuchungenPage }),
  createRoute({ getParentRoute: () => prototypRoute, path: 'buchungen/neu', validateSearch: validateBuchungNeuSuche, component: BuchungFormPage }),
  createRoute({ getParentRoute: () => prototypRoute, path: 'buchungen/$buchungId', component: BuchungFormPage }),
  createRoute({ getParentRoute: () => prototypRoute, path: 'belege', validateSearch: validateBelegSuche, component: BelegpruefungPage }),
  createRoute({ getParentRoute: () => prototypRoute, path: 'anlagen', validateSearch: validateAnlagenSuche, component: AnlagenPage }),
  createRoute({ getParentRoute: () => prototypRoute, path: 'uva', validateSearch: validateUvaSuche, component: UvaPage }),
  createRoute({ getParentRoute: () => prototypRoute, path: 'beleg-aufnehmen', component: BelegAufnehmenPage }),
  createRoute({ getParentRoute: () => prototypRoute, path: 'einnahmen-ausgaben', component: EinnahmenAusgabenPage }),
  createRoute({ getParentRoute: () => prototypRoute, path: 'fahrten', component: FahrtenPage }),
  createRoute({ getParentRoute: () => prototypRoute, path: 'eigenverbrauch', component: EigenverbrauchPage }),
  createRoute({ getParentRoute: () => prototypRoute, path: 'export', component: ExportPage }),
  createRoute({ getParentRoute: () => prototypRoute, path: 'uebernahme', component: UebernahmePage }),
] as const

const stammdatenIndexRoute = createRoute({
  getParentRoute: () => mandantRoute,
  path: 'stammdaten',
  beforeLoad: ({ params }) => {
    throw redirect({ to: '/m/$mandantId/stammdaten/$section', params: { mandantId: params.mandantId, section: 'allgemein' }, replace: true })
  },
})

const stammdatenRoute = createRoute({
  getParentRoute: () => mandantRoute,
  path: 'stammdaten/$section',
  beforeLoad: ({ params }) => {
    if (!stammdatenSections.some((section) => section.key === params.section)) {
      throw notFound()
    }
  },
  component: StammdatenPage,
})

const accountRoute = createRoute({ getParentRoute: () => rootRoute, path: 'zugang', component: AccountPage })
const galleryRoute = createRoute({ getParentRoute: () => rootRoute, path: 'bausteine', component: GalleryPage })

// The server refuses the administration to everyone else anyway; this only avoids empty pages.
const adminRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: 'verwaltung',
  beforeLoad: ({ context }) => {
    if (!context.user.isAdmin) {
      throw redirect({ to: '/', replace: true })
    }
  },
})

const adminUsersRoute = createRoute({ getParentRoute: () => adminRoute, path: 'benutzer', component: UsersPage })
const adminMandantenRoute = createRoute({ getParentRoute: () => adminRoute, path: 'mandanten', component: MandantenAdminPage })
const adminAuditRoute = createRoute({ getParentRoute: () => adminRoute, path: 'protokoll', component: AdminAuditPage })
const adminBackupRoute = createRoute({ getParentRoute: () => adminRoute, path: 'sicherung', component: BackupPage })

const routeTree = rootRoute.addChildren([
  indexRoute,
  chooserRoute,
  mandantRoute.addChildren([
    mandantHomeRoute,
    mandantAuditRoute,
    stammdatenIndexRoute,
    stammdatenRoute,
    prototypRoute.addChildren(prototypPages),
  ]),
  accountRoute,
  galleryRoute,
  adminRoute.addChildren([adminUsersRoute, adminMandantenRoute, adminAuditRoute, adminBackupRoute]),
])

export function createAppRouter(context: RouterContext) {
  return createRouter({ routeTree, context, defaultPreload: 'intent', scrollRestoration: true })
}

declare module '@tanstack/react-router' {
  interface Register {
    router: ReturnType<typeof createAppRouter>
  }
}
