import { Link } from '@tanstack/react-router'
import type { ReactNode } from 'react'
import type { PruefVerweis } from '../api/pruefung.ts'

/**
 * The way to a record a hint is about, by the addresses the pages already have: a Buchung, the Beleg in the Belegprüfung,
 * the master data, the UVA period, the Wirtschaftsgut, the Eigenverbrauch, the Einnahmen-Ausgaben-Rechnung – in the year
 * of the record. Master data opens on its section; the record is named in the hint.
 */
export function VerweisLink({
  mandantId,
  jahr,
  verweis,
  className,
  children,
}: {
  mandantId: string
  jahr: number
  verweis: PruefVerweis
  className?: string
  children?: ReactNode
}) {
  const text = children ?? verweis.bezeichnung
  const imJahr = { jahr: verweis.jahr ?? jahr }
  switch (verweis.art) {
    case 'Buchung':
      return (
        <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: verweis.kennung }} search={imJahr} className={className}>
          {text}
        </Link>
      )
    case 'Beleg':
      return (
        <Link to="/m/$mandantId/belege" params={{ mandantId }} search={{ ...imJahr, beleg: verweis.kennung }} className={className}>
          {text}
        </Link>
      )
    case 'UvaZeitraum':
      return (
        <Link to="/m/$mandantId/uva" params={{ mandantId }} search={{ ...imJahr, zeitraum: verweis.kennung }} className={className}>
          {text}
        </Link>
      )
    case 'Wirtschaftsgut':
      return (
        <Link to="/m/$mandantId/anlagen" params={{ mandantId }} search={{ ...imJahr, wirtschaftsgut: verweis.kennung }} className={className}>
          {text}
        </Link>
      )
    case 'Eigenverbrauch':
      return (
        <Link to="/m/$mandantId/eigenverbrauch" params={{ mandantId }} search={imJahr} className={className}>
          {text}
        </Link>
      )
    case 'EinnahmenAusgaben':
      return (
        <Link to="/m/$mandantId/einnahmen-ausgaben" params={{ mandantId }} search={imJahr} className={className}>
          {text}
        </Link>
      )
    case 'Kleinunternehmer':
      return (
        <Link to="/m/$mandantId/rechnungen" params={{ mandantId }} search={imJahr} className={className}>
          {text}
        </Link>
      )
    case 'Sozialversicherung':
      return (
        <Link to="/m/$mandantId" params={{ mandantId }} search={imJahr} className={className}>
          {text}
        </Link>
      )
    case 'Geschaeftspartner':
    case 'Kategorie':
    case 'Vorlage':
    case 'TechnischeAnlage':
      return (
        <Link to="/m/$mandantId/stammdaten/$section" params={{ mandantId, section: stammdatenAbschnitt[verweis.art] }} search={imJahr} className={className}>
          {text}
        </Link>
      )
  }
}

const stammdatenAbschnitt = {
  Geschaeftspartner: 'partner',
  Kategorie: 'kategorien',
  Vorlage: 'vorlagen',
  TechnischeAnlage: 'standorte',
} as const
