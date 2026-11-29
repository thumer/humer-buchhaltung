import { Outlet } from '@tanstack/react-router'
import { NotFoundPage } from '../app/AppShell.tsx'
import { MandantHomePage } from '../pages/MandantPages.tsx'
import { StartPage } from './pages/StartPage.tsx'
import { usePrototype } from './usePrototype.ts'

/** Frame of the prototype pages: outside demo mode they answer like an address that does not exist. */
export function PrototypeGate() {
  return usePrototype() ? <Outlet /> : <NotFoundPage />
}

/** Home page of a Mandant: in demo mode the prototype start page, otherwise today's page. */
export function MandantStart() {
  return usePrototype() ? <StartPage /> : <MandantHomePage />
}
