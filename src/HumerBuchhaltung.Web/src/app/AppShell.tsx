import { useQuery } from '@tanstack/react-query'
import { Link, Outlet, useLocation, useNavigate, useParams, useRouteContext, useSearch, type ErrorComponentProps } from '@tanstack/react-router'
import {
  Banknote,
  BookOpen,
  Briefcase,
  Building2,
  Calculator,
  CalendarDays,
  Camera,
  Car,
  ChevronsUpDown,
  ClipboardList,
  DatabaseBackup,
  FileDown,
  FileInput,
  FileSearch,
  FileText,
  FolderCog,
  Handshake,
  History,
  Home,
  HousePlug,
  Inbox,
  Landmark,
  Laptop,
  ListChecks,
  Lock,
  Mail,
  Menu as MenuIcon,
  MessagesSquare,
  ReceiptText,
  ScrollText,
  SolarPanel,
  Users,
  X,
} from 'lucide-react'
import { Dialog as RadixDialog } from 'radix-ui'
import { useState, type ReactNode } from 'react'
import { useEingangAnzahl } from '../api/offenePunkte.ts'
import { backupStatusQuery, ownMandantenQuery } from '../api/queries.ts'
import { useSession } from '../auth/session.tsx'
import { PostfachWarnung } from '../postfach/PostfachWarnung.tsx'
import { Button } from '../ui/Button.tsx'
import { cx } from '../ui/cx.ts'
import { Badge, Notice } from '../ui/Feedback.tsx'
import { PageHeader } from '../ui/Layout.tsx'
import { Menu, MenuChoice, MenuItem, MenuLabel, MenuSeparator } from '../ui/Menu.tsx'
import { setTheme, useTheme } from '../ui/theme.ts'
import { useBereiche } from './bereiche.ts'
import { jahrAus, lastMandant, selectableYears } from './mandantContext.ts'

/**
 * Frame of the signed-in application. The Mandant and the year one is working in are visible
 * on every page and can be switched from everywhere. On a wide screen the navigation stands
 * on the left; on a phone it opens from the menu button.
 */
export function AppShell() {
  const [drawerOpen, setDrawerOpen] = useState(false)
  const routeMandantId = useParams({ strict: false }).mandantId
  const { data: own } = useQuery(ownMandantenQuery)

  // On pages outside a Mandant (own account, administration) the navigation keeps pointing
  // to the Mandant one worked in last, so that the way back is one click.
  const remembered = lastMandant()
  const mandantId = routeMandantId ?? own?.find((mandant) => mandant.id === remembered)?.id

  return (
    <div className="min-h-dvh lg:grid lg:grid-cols-[17rem_minmax(0,1fr)]">
      <aside className="no-print sticky top-0 hidden h-dvh flex-col border-r border-line bg-surface lg:flex">
        <Sidebar mandantId={mandantId} />
      </aside>

      <div className="flex min-w-0 flex-col">
        <header className="no-print sticky top-0 z-30 flex h-14 items-center gap-2 border-b border-line bg-surface px-3 sm:px-6 lg:static lg:h-16 lg:border-none lg:bg-transparent lg:px-10">
          <button
            type="button"
            aria-label="Menü öffnen"
            onClick={() => setDrawerOpen(true)}
            className="grid size-11 place-items-center rounded-control hover:bg-sunken lg:hidden"
          >
            <MenuIcon aria-hidden="true" className="size-6" />
          </button>
          <div className="min-w-0 flex-1 lg:hidden">
            <MandantSwitcher mandantId={mandantId} compact />
          </div>
          <div className="ml-auto flex items-center gap-1 sm:gap-2">
            {routeMandantId ? <BelegAufnehmenButton mandantId={routeMandantId} /> : null}
            {routeMandantId ? <YearSwitcher /> : null}
            {/* On a phone the name of the Mandant needs the room; the own account moves into the menu there. */}
            <div className="max-sm:hidden">
              <UserMenu />
            </div>
          </div>
        </header>

        {/* The calm reading width; a work screen with a document beside its fields asks for more (WidePage). */}
        <main className="mx-auto w-full max-w-5xl flex-1 px-4 pt-6 pb-16 sm:px-6 lg:px-10 lg:pt-4 has-[[data-wide-page]]:max-w-[110rem]">
          <BackupWarning />
          <PostfachBanner />
          <Outlet />
        </main>
      </div>

      <RadixDialog.Root open={drawerOpen} onOpenChange={setDrawerOpen}>
        <RadixDialog.Portal>
          <RadixDialog.Overlay className="fixed inset-0 z-40 bg-overlay lg:hidden" />
          <RadixDialog.Content className="fixed inset-y-0 left-0 z-50 flex w-[min(20rem,calc(100%-3rem))] flex-col bg-surface shadow-2xl lg:hidden">
            <RadixDialog.Title className="sr-only">Menü</RadixDialog.Title>
            <RadixDialog.Description className="sr-only">Mandant wählen und zu einem Bereich wechseln</RadixDialog.Description>
            <RadixDialog.Close
              aria-label="Menü schließen"
              className="absolute top-2.5 right-2.5 grid size-11 place-items-center rounded-control text-ink-muted hover:bg-sunken"
            >
              <X aria-hidden="true" className="size-5" />
            </RadixDialog.Close>
            <Sidebar mandantId={mandantId} onNavigate={() => setDrawerOpen(false)} />
            <div className="border-t border-line p-3 sm:hidden">
              <UserMenu inDrawer onNavigate={() => setDrawerOpen(false)} />
            </div>
          </RadixDialog.Content>
        </RadixDialog.Portal>
      </RadixDialog.Root>
    </div>
  )
}

function Sidebar({ mandantId, onNavigate }: { mandantId: string | undefined; onNavigate?: () => void }) {
  const { user } = useRouteContext({ from: '__root__' })

  return (
    <>
      <div className="px-5 pt-5 pb-3">
        <Link to="/" onClick={onNavigate} className="text-[0.8125rem] font-semibold tracking-[0.08em] text-accent uppercase no-underline">
          Humer Buchhaltung
        </Link>
      </div>

      <div className="px-3 pb-2">
        <MandantSwitcher mandantId={mandantId} onNavigate={onNavigate} />
      </div>

      <nav aria-label="Bereiche" className="flex-1 overflow-y-auto px-3 py-2">
        {mandantId ? (
          <MandantNavItems mandantId={mandantId} onNavigate={onNavigate} />
        ) : (
          <p className="px-2.5 py-2 text-sm text-ink-muted">Zuerst einen Mandanten wählen.</p>
        )}

        {user.isAdmin ? (
          <>
            <NavGroupLabel>Verwaltung</NavGroupLabel>
            <ul className="grid gap-0.5">
              <NavItem icon={<Users />} onNavigate={onNavigate}>
                <Link to="/verwaltung/benutzer">Benutzer</Link>
              </NavItem>
              <NavItem icon={<Building2 />} onNavigate={onNavigate}>
                <Link to="/verwaltung/mandanten">Mandanten</Link>
              </NavItem>
              <NavItem icon={<ScrollText />} onNavigate={onNavigate}>
                <Link to="/verwaltung/protokoll">Protokoll</Link>
              </NavItem>
              <NavItem icon={<DatabaseBackup />} onNavigate={onNavigate}>
                <Link to="/verwaltung/sicherung">Sicherung</Link>
              </NavItem>
              <NavItem icon={<Mail />} onNavigate={onNavigate}>
                <Link to="/verwaltung/postfach">Postfach</Link>
              </NavItem>
              <NavItem icon={<BookOpen />} onNavigate={onNavigate}>
                <Link to="/verwaltung/unterlagen">Unterlagen</Link>
              </NavItem>
            </ul>
          </>
        ) : null}
      </nav>
    </>
  )
}

/**
 * The pages of a Mandant: first the daily work (what came in, what is booked, the Belege), then
 * the Auswertungen of the year, the Arbeitnehmerveranlagung of a Privatperson, then the Mandant
 * itself. What cannot apply to the Mandant in the chosen year stays out of the menu (`useBereiche`).
 */
function MandantNavItems({ mandantId, onNavigate }: { mandantId: string; onNavigate?: () => void }) {
  const jahr = jahrAus(useSearch({ strict: false }).jahr)
  const waiting = useEingangAnzahl(mandantId, jahr)
  const bereiche = useBereiche(mandantId, jahr)
  const auswertungen = bereiche.uva || bereiche.betrieb || bereiche.eigenverbrauch

  return (
    <>
      <ul className="grid gap-0.5">
        <NavItem icon={<Home />} onNavigate={onNavigate}>
          <Link to="/m/$mandantId" params={{ mandantId }} activeOptions={{ exact: true }}>
            Start
          </Link>
        </NavItem>
        <NavItem icon={<Inbox />} onNavigate={onNavigate}>
          <Link to="/m/$mandantId/eingang" params={{ mandantId }}>
            Eingang
            {waiting ? (
              <span className="ml-auto">
                <Badge tone="accent">
                  {waiting}
                  <span className="sr-only"> zu bestätigen</span>
                </Badge>
              </span>
            ) : null}
          </Link>
        </NavItem>
        <NavItem icon={<ReceiptText />} onNavigate={onNavigate}>
          <Link to="/m/$mandantId/buchungen" params={{ mandantId }}>
            Buchungen
          </Link>
        </NavItem>
        {bereiche.rechnungen ? (
          <NavItem icon={<FileText />} onNavigate={onNavigate}>
            <Link to="/m/$mandantId/rechnungen" params={{ mandantId }}>
              Rechnungen
            </Link>
          </NavItem>
        ) : null}
        <NavItem icon={<FileSearch />} onNavigate={onNavigate}>
          <Link to="/m/$mandantId/belege" params={{ mandantId }}>
            Belege
          </Link>
        </NavItem>
        {bereiche.betrieb ? (
          <NavItem icon={<Banknote />} onNavigate={onNavigate}>
            <Link to="/m/$mandantId/bank" params={{ mandantId }}>
              Bank
            </Link>
          </NavItem>
        ) : null}
        {bereiche.vermittlung ? (
          <NavItem icon={<Handshake />} onNavigate={onNavigate}>
            <Link to="/m/$mandantId/vermittlungsfaelle" params={{ mandantId }}>
              Vermittlungsfälle
            </Link>
          </NavItem>
        ) : null}
        <NavItem icon={<MessagesSquare />} onNavigate={onNavigate}>
          <Link to="/m/$mandantId/assistent" params={{ mandantId }}>
            Assistent
          </Link>
        </NavItem>
      </ul>

      {auswertungen ? (
        <>
          <NavGroupLabel>Auswertungen</NavGroupLabel>
          <ul className="grid gap-0.5">
            {bereiche.uva ? (
              <NavItem icon={<Landmark />} onNavigate={onNavigate}>
                <Link to="/m/$mandantId/uva" params={{ mandantId }}>
                  UVA
                </Link>
              </NavItem>
            ) : null}
            {bereiche.betrieb ? (
              <>
                <NavItem icon={<Calculator />} onNavigate={onNavigate}>
                  <Link to="/m/$mandantId/einnahmen-ausgaben" params={{ mandantId }}>
                    Einnahmen-Ausgaben
                  </Link>
                </NavItem>
                <NavItem icon={<SolarPanel />} onNavigate={onNavigate}>
                  <Link to="/m/$mandantId/anlagen" params={{ mandantId }}>
                    Anlagen
                  </Link>
                </NavItem>
                <NavItem icon={<Car />} onNavigate={onNavigate}>
                  <Link to="/m/$mandantId/fahrten" params={{ mandantId }}>
                    Fahrten
                  </Link>
                </NavItem>
              </>
            ) : null}
            {bereiche.eigenverbrauch ? (
              <NavItem icon={<HousePlug />} onNavigate={onNavigate}>
                <Link to="/m/$mandantId/eigenverbrauch" params={{ mandantId }}>
                  Eigenverbrauch
                </Link>
              </NavItem>
            ) : null}
            {bereiche.betrieb ? (
              <NavItem icon={<ListChecks />} onNavigate={onNavigate}>
                <Link to="/m/$mandantId/pruefung" params={{ mandantId }}>
                  Prüfung
                </Link>
              </NavItem>
            ) : null}
            {bereiche.betrieb ? (
              <NavItem icon={<FileDown />} onNavigate={onNavigate}>
                <Link to="/m/$mandantId/export" params={{ mandantId }}>
                  Export
                </Link>
              </NavItem>
            ) : null}
            {bereiche.jahresabschluss ? (
              <NavItem icon={<Lock />} onNavigate={onNavigate}>
                <Link to="/m/$mandantId/abschluss" params={{ mandantId }}>
                  Jahr abschließen
                </Link>
              </NavItem>
            ) : null}
          </ul>
        </>
      ) : null}

      {/*
        The Arbeitnehmerveranlagung of a Privatperson: the Ausfüllhilfe of the L 1, the Lohnzettel, and the Arbeitsmittel –
        the asset register under its private name. A Privatperson that also runs a business has it under „Anlagen“ already.
      */}
      {bereiche.veranlagung ? (
        <>
          <NavGroupLabel>Arbeitnehmerveranlagung</NavGroupLabel>
          <ul className="grid gap-0.5">
            <NavItem icon={<ClipboardList />} onNavigate={onNavigate}>
              <Link to="/m/$mandantId/veranlagung" params={{ mandantId }}>
                Veranlagung
              </Link>
            </NavItem>
            <NavItem icon={<Briefcase />} onNavigate={onNavigate}>
              <Link to="/m/$mandantId/lohnzettel" params={{ mandantId }}>
                Lohnzettel
              </Link>
            </NavItem>
            {bereiche.betrieb ? null : (
              <NavItem icon={<Laptop />} onNavigate={onNavigate}>
                <Link to="/m/$mandantId/anlagen" params={{ mandantId }}>
                  Arbeitsmittel
                </Link>
              </NavItem>
            )}
          </ul>
        </>
      ) : null}

      <NavGroupLabel>Mandant</NavGroupLabel>
      <ul className="grid gap-0.5">
        <NavItem icon={<FolderCog />} onNavigate={onNavigate}>
          <Link to="/m/$mandantId/stammdaten" params={{ mandantId }}>
            Stammdaten
          </Link>
        </NavItem>
        {bereiche.betrieb ? (
          <NavItem icon={<FileInput />} onNavigate={onNavigate}>
            <Link to="/m/$mandantId/uebernahme" params={{ mandantId }}>
              Übernahme
            </Link>
          </NavItem>
        ) : null}
        <NavItem icon={<History />} onNavigate={onNavigate}>
          <Link to="/m/$mandantId/protokoll" params={{ mandantId }}>
            Änderungsprotokoll
          </Link>
        </NavItem>
      </ul>
    </>
  )
}

/** The heading of a group in the navigation. */
function NavGroupLabel({ children }: { children: ReactNode }) {
  return <p className="mt-6 px-2.5 pb-1.5 text-sm text-ink-muted">{children}</p>
}

/** On a phone, taking a picture of a Beleg is one tap from every page of the Mandant. */
function BelegAufnehmenButton({ mandantId }: { mandantId: string }) {
  return (
    <Link
      to="/m/$mandantId/beleg-aufnehmen"
      params={{ mandantId }}
      aria-label="Beleg aufnehmen"
      className="grid size-11 place-items-center rounded-control text-ink hover:bg-sunken lg:hidden"
    >
      <Camera aria-hidden="true" className="size-6" />
    </Link>
  )
}

/**
 * Tells administrators on every page when the backup needs attention: data without a
 * current backup is the one thing here that cannot be repaired afterwards.
 */
function BackupWarning() {
  const { user } = useRouteContext({ from: '__root__' })
  const onBackupPage = useLocation({ select: (location) => location.pathname.startsWith('/verwaltung/sicherung') })
  const { data: status } = useQuery({ ...backupStatusQuery, enabled: user.isAdmin })
  if (!status || status.state === 'Current' || onBackupPage) {
    return null
  }

  const text = {
    Overdue: `Seit mehr als ${status.overdueAfterHours} Stunden ist keine Sicherung angekommen.`,
    Waiting: 'Die Sicherung ist eingerichtet, aber es ist noch keine angekommen.',
    NotSetUp: 'Die Sicherung ist noch nicht eingerichtet. Bis dahin gehören keine echten Daten in die Anwendung.',
  }[status.state]

  return (
    <Notice kind={status.state === 'Overdue' ? 'error' : 'warning'} className="no-print mb-6">
      {text} <Link to="/verwaltung/sicherung">Zur Sicherung</Link>
    </Notice>
  )
}

/** Tells administrators when a mailbox of the Postfachimport has to be connected again. */
function PostfachBanner() {
  const { user } = useRouteContext({ from: '__root__' })
  return <PostfachWarnung isAdmin={user.isAdmin} />
}

/** One entry of the navigation. The link inside marks itself as the current page. */
function NavItem({ icon, onNavigate, children }: { icon: ReactNode; onNavigate?: () => void; exact?: boolean; children: ReactNode }) {
  return (
    <li
      onClick={onNavigate}
      className={cx(
        'relative [&>a]:flex [&>a]:min-h-11 [&>a]:items-center [&>a]:gap-3 [&>a]:rounded-control [&>a]:py-2 [&>a]:pr-3 [&>a]:pl-11',
        '[&>a]:text-ink-muted [&>a]:no-underline [&>a]:hover:bg-sunken [&>a]:hover:text-ink',
        '[&>a[aria-current=page]]:bg-accent-soft [&>a[aria-current=page]]:font-semibold [&>a[aria-current=page]]:text-accent',
        '[&_svg]:pointer-events-none [&_svg]:absolute [&_svg]:top-1/2 [&_svg]:left-3 [&_svg]:size-5 [&_svg]:-translate-y-1/2 [&_svg]:text-ink-muted',
      )}
    >
      <span aria-hidden="true">{icon}</span>
      {children}
    </li>
  )
}

/** Shows the Mandant one is working in and switches to another one. */
function MandantSwitcher({ mandantId, compact, onNavigate }: { mandantId: string | undefined; compact?: boolean; onNavigate?: () => void }) {
  const navigate = useNavigate()
  const { data: mandanten } = useQuery(ownMandantenQuery)
  const current = mandanten?.find((mandant) => mandant.id === mandantId)

  return (
    <Menu
      label={current ? `Mandant wechseln, aktuell ${current.name}` : 'Mandant wählen'}
      triggerClassName={cx(
        'flex w-full min-w-0 items-center justify-between gap-2 rounded-control text-left hover:bg-sunken',
        compact ? 'min-h-11 px-2' : 'min-h-14 border border-line px-3 py-2',
      )}
      trigger={
        <>
          <span className="grid min-w-0">
            {/* In the phone header a long name takes two lines rather than being cut off after a few letters. */}
            <span className={cx('font-semibold', compact ? 'line-clamp-2 text-[0.9375rem] leading-tight [overflow-wrap:anywhere] sm:text-base' : 'truncate')}>
              {current?.name ?? 'Mandant wählen'}
            </span>
            {current && !compact ? <span className="truncate text-sm text-ink-muted">{current.type}</span> : null}
          </span>
          <ChevronsUpDown aria-hidden="true" className="size-4 shrink-0 text-ink-muted" />
        </>
      }
    >
      <MenuLabel>Meine Mandanten</MenuLabel>
      {(mandanten ?? []).map((mandant) => (
        <MenuChoice
          key={mandant.id}
          checked={mandant.id === mandantId}
          onSelect={() => {
            onNavigate?.()
            void navigate({ to: '/m/$mandantId', params: { mandantId: mandant.id } })
          }}
        >
          <span className="grid">
            <span>{mandant.name}</span>
            <span className="text-sm font-normal text-ink-muted">{mandant.type}</span>
          </span>
        </MenuChoice>
      ))}
      {mandanten?.length === 0 ? <p className="px-2.5 py-2 text-ink-muted">Noch kein Mandant zugeordnet.</p> : null}
      <MenuSeparator />
      <MenuItem
        onSelect={() => {
          onNavigate?.()
          void navigate({ to: '/mandanten' })
        }}
      >
        Alle meine Mandanten anzeigen
      </MenuItem>
    </Menu>
  )
}

/** Shows the year one is working in and switches it, staying on the same page. */
function YearSwitcher() {
  const navigate = useNavigate()
  const chosen = jahrAus(useSearch({ strict: false }).jahr)

  return (
    <Menu
      align="end"
      label={`Jahr wechseln, aktuell ${chosen}`}
      triggerClassName="flex min-h-11 items-center gap-2 rounded-control px-2 font-semibold tabular-nums hover:bg-sunken sm:px-3"
      trigger={
        <>
          <CalendarDays aria-hidden="true" className="size-5 text-ink-muted max-sm:hidden" />
          {chosen}
        </>
      }
    >
      <MenuLabel>Jahr</MenuLabel>
      {selectableYears().map((year) => (
        <MenuChoice
          key={year}
          checked={year === chosen}
          onSelect={() => void navigate({ to: '.', search: (previous: Record<string, unknown>) => ({ ...previous, jahr: year }) } as never)}
        >
          <span className="tabular-nums">{year}</span>
        </MenuChoice>
      ))}
    </Menu>
  )
}

/** The own account. `inDrawer`: at the foot of the phone menu, full width with the name; choosing a page closes the menu. */
function UserMenu({ inDrawer, onNavigate }: { inDrawer?: boolean; onNavigate?: () => void }) {
  const { user } = useRouteContext({ from: '__root__' })
  const { signOut } = useSession()
  const navigate = useNavigate()
  const theme = useTheme()
  const name = user.displayName || user.email
  const initials = name
    .split(/\s+/)
    .slice(0, 2)
    .map((part) => part[0]?.toUpperCase() ?? '')
    .join('')

  return (
    <Menu
      align={inDrawer ? 'start' : 'end'}
      label={`Menü für ${name}`}
      triggerClassName={
        inDrawer
          ? 'flex min-h-11 w-full min-w-0 items-center gap-2.5 rounded-control px-2.5 text-left hover:bg-sunken'
          : 'flex min-h-11 items-center gap-2.5 rounded-control px-1.5 hover:bg-sunken sm:px-2.5'
      }
      trigger={
        <>
          <span aria-hidden="true" className="grid size-8 shrink-0 place-items-center rounded-full bg-accent-soft text-sm font-semibold text-accent">
            {initials}
          </span>
          <span className={inDrawer ? 'min-w-0 truncate' : 'hidden max-w-40 truncate sm:block'}>{name}</span>
        </>
      }
    >
      <MenuLabel>{user.email}</MenuLabel>
      <MenuItem
        onSelect={() => {
          onNavigate?.()
          void navigate({ to: '/zugang' })
        }}
      >
        Mein Zugang
      </MenuItem>
      <MenuSeparator />
      <MenuLabel>Darstellung</MenuLabel>
      <MenuChoice checked={theme === 'system'} onSelect={() => setTheme('system')}>
        Wie das Gerät
      </MenuChoice>
      <MenuChoice checked={theme === 'light'} onSelect={() => setTheme('light')}>
        Hell
      </MenuChoice>
      <MenuChoice checked={theme === 'dark'} onSelect={() => setTheme('dark')}>
        Dunkel
      </MenuChoice>
      <MenuSeparator />
      <MenuItem
        onSelect={() => {
          onNavigate?.()
          void navigate({ to: '/bausteine' })
        }}
      >
        Bausteine der Oberfläche
      </MenuItem>
      <MenuItem onSelect={() => void signOut()}>Abmelden</MenuItem>
    </Menu>
  )
}

export function NotFoundPage() {
  return (
    <>
      <PageHeader title="Seite nicht gefunden" lead="Unter dieser Adresse gibt es nichts. Vielleicht wurde sie falsch abgetippt oder gibt es nicht mehr." />
      <p className="mt-6">
        <Link to="/">Zur Startseite</Link>
      </p>
    </>
  )
}

export function ErrorPage({ error, reset }: ErrorComponentProps) {
  return (
    <div className="mx-auto max-w-prose px-4 py-10">
      <PageHeader title="Das hat nicht funktioniert" />
      <Notice kind="error" className="mt-6">
        {error instanceof Error ? error.message : 'Unbekannter Fehler.'}
      </Notice>
      <div className="mt-4">
        <Button onClick={reset}>Erneut versuchen</Button>
      </div>
    </div>
  )
}
