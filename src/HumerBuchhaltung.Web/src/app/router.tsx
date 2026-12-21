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
import { BankBuchungPage } from '../bank/BankBuchungPage.tsx'
import { BankPage } from '../bank/BankPage.tsx'
import { validateBankSuche } from '../bank/texte.ts'
import { EinnahmenAusgabenPage } from '../auswertung/EinnahmenAusgabenPage.tsx'
import { DoppeltePage } from '../doppelte/DoppeltePage.tsx'
import { validateDoppelteSuche } from '../doppelte/texte.ts'
import { EigenverbrauchPage } from '../eigenverbrauch/EigenverbrauchPage.tsx'
import { FahrtenPage } from '../fahrten/FahrtenPage.tsx'
import { ExportPage } from '../export/ExportPage.tsx'
import { JahresabschlussPage } from '../jahresabschluss/JahresabschlussPage.tsx'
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
import { StartPage } from '../prototype/pages/StartPage.tsx'
import { UvaPage } from '../prototype/pages/UvaPage.tsx'
import {
  validateAnlagenSuche,
  validateBelegSuche,
  validateBuchungenSuche,
  validateBuchungNeuSuche,
  validateEingangSuche,
  validateUvaSuche,
} from '../prototype/search.ts'
import { PostfachVerbundenPage } from '../postfach/PostfachVerbundenPage.tsx'
import { PostfachVerwaltungPage } from '../postfach/PostfachVerwaltungPage.tsx'
import { PruefungPage } from '../pruefung/PruefungPage.tsx'
import { validatePruefungSuche } from '../pruefung/suche.ts'
import { NeueRechnungPage, RechnungPage, validateEntwurfSuche, validateRechnungSuche } from '../rechnungen/RechnungPage.tsx'
import { RechnungenPage } from '../rechnungen/RechnungenPage.tsx'
import { validateRechnungenSuche } from '../rechnungen/texte.ts'
import { UebernehmenPage as RechnungUebernehmenPage } from '../rechnungen/UebernehmenPage.tsx'
import { AssistentPage, AssistentThreadPage } from '../assistent/AssistentPage.tsx'
import { AdminUnterlagePage, AdminUnterlagenPage, MandantUnterlagePage, MandantUnterlagenPage } from '../steuerwissen/UnterlagenPages.tsx'
import { UebernahmePage } from '../uebernahme/UebernahmePage.tsx'
import { LohnzettelPage } from '../veranlagung/LohnzettelPage.tsx'
import { VeranlagungPage } from '../veranlagung/VeranlagungPage.tsx'
import { validateVermittlungsfaelleSuche } from '../vermittlung/suche.ts'
import { VermittlungsfaellePage } from '../vermittlung/VermittlungsfaellePage.tsx'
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

const mandantHomeRoute = createRoute({ getParentRoute: () => mandantRoute, path: '/', component: StartPage })
const mandantAuditRoute = createRoute({ getParentRoute: () => mandantRoute, path: 'protokoll', component: MandantAuditPage })

// The work screens of a Mandant. They grew out of the clickable prototype and still live in
// src/prototype/pages; all of them run on the API.
const workPages = [
  createRoute({ getParentRoute: () => mandantRoute, path: 'eingang', validateSearch: validateEingangSuche, component: EingangPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'buchungen', validateSearch: validateBuchungenSuche, component: BuchungenPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'buchungen/neu', validateSearch: validateBuchungNeuSuche, component: BuchungFormPage }),
  // A fixed word like „neu“: the router prefers it to the address of a single Buchung below.
  createRoute({ getParentRoute: () => mandantRoute, path: 'buchungen/doppelte', validateSearch: validateDoppelteSuche, component: DoppeltePage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'buchungen/$buchungId', component: BuchungFormPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'belege', validateSearch: validateBelegSuche, component: BelegpruefungPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'beleg-aufnehmen', component: BelegAufnehmenPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'uva', validateSearch: validateUvaSuche, component: UvaPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'einnahmen-ausgaben', component: EinnahmenAusgabenPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'anlagen', validateSearch: validateAnlagenSuche, component: AnlagenPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'fahrten', component: FahrtenPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'veranlagung', component: VeranlagungPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'lohnzettel', component: LohnzettelPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'eigenverbrauch', component: EigenverbrauchPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'pruefung', validateSearch: validatePruefungSuche, component: PruefungPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'export', component: ExportPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'abschluss', component: JahresabschlussPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'uebernahme', component: UebernahmePage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'vermittlungsfaelle', validateSearch: validateVermittlungsfaelleSuche, component: VermittlungsfaellePage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'rechnungen', validateSearch: validateRechnungenSuche, component: RechnungenPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'rechnungen/neu', validateSearch: validateEntwurfSuche, component: NeueRechnungPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'rechnungen/uebernehmen', component: RechnungUebernehmenPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'rechnungen/$rechnungId', validateSearch: validateRechnungSuche, component: RechnungPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'assistent', component: AssistentPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'assistent/$threadId', component: AssistentThreadPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'bank', validateSearch: validateBankSuche, component: BankPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'bank/zeile/$bewegungId/buchung', component: BankBuchungPage }),
  createRoute({ getParentRoute: () => mandantRoute, path: 'assistent/unterlagen', component: MandantUnterlagenPage }),
  createRoute({
    getParentRoute: () => mandantRoute,
    path: 'assistent/unterlagen/$bereich/$unterlageId',
    beforeLoad: ({ params }) => {
      if (params.bereich !== 'allgemein' && params.bereich !== 'eigen') throw notFound()
    },
    component: MandantUnterlagePage,
  }),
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
const adminPostfachRoute = createRoute({ getParentRoute: () => adminRoute, path: 'postfach', component: PostfachVerwaltungPage })
// Where the provider sends the browser back after signing in; code and state arrive in the fragment.
const adminPostfachVerbundenRoute = createRoute({ getParentRoute: () => adminRoute, path: 'postfach/verbunden', component: PostfachVerbundenPage })
const adminUnterlagenRoute = createRoute({ getParentRoute: () => adminRoute, path: 'unterlagen', component: AdminUnterlagenPage })
const adminUnterlageRoute = createRoute({ getParentRoute: () => adminRoute, path: 'unterlagen/$unterlageId', component: AdminUnterlagePage })

const routeTree = rootRoute.addChildren([
  indexRoute,
  chooserRoute,
  mandantRoute.addChildren([
    mandantHomeRoute,
    mandantAuditRoute,
    stammdatenIndexRoute,
    stammdatenRoute,
    ...workPages,
  ]),
  accountRoute,
  galleryRoute,
  adminRoute.addChildren([
    adminUsersRoute,
    adminMandantenRoute,
    adminAuditRoute,
    adminBackupRoute,
    adminPostfachRoute,
    adminPostfachVerbundenRoute,
    adminUnterlagenRoute,
    adminUnterlageRoute,
  ]),
])

export function createAppRouter(context: RouterContext) {
  return createRouter({ routeTree, context, defaultPreload: 'intent', scrollRestoration: true })
}

declare module '@tanstack/react-router' {
  interface Register {
    router: ReturnType<typeof createAppRouter>
  }

  /**
   * What one page hands the next in the history, never in the address (it may hold texts of the books): the draft of a
   * question for a new thread of the Assistent, and the key of the Prüfhinweis to show again on the page of the Prüfung.
   */
  interface HistoryState {
    entwurf?: string
    pruefhinweis?: string
  }
}
