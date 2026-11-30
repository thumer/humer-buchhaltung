// Pages scanned but not yet stored, kept in the browser's IndexedDB on this device, so that an
// accidental reload, a tab that iOS closed in the background or a tap on another page loses
// nothing. Only this device sees them: nothing is sent anywhere until the person stores the scan.
//
// Each draft belongs to one person, one Mandant and one purpose (the key, see `scanDraftKey`),
// so that another person signing in on the same browser never sees them. A draft that nobody
// came back to for a week is deleted the next time any scan opens. Storing the scan, or
// discarding it, deletes the draft at once.

import type { Quad, Size } from './geometry.ts'
import type { Rotation } from './pageList.ts'
import type { ScanFilter } from './settings.ts'

/** Where a page came from: the live camera in the page, the camera app of the phone, or a file. */
export type CaptureOrigin = 'live' | 'camera-app' | 'file'

const DB_NAME = 'hb-scan'
const DB_VERSION = 1
const DRAFTS = 'drafts'
const PAGES = 'pages'
const BY_DRAFT = 'byDraft'

/** A draft nobody came back to for this long is deleted. */
export const DRAFT_LIFETIME_MS = 7 * 24 * 60 * 60 * 1000

export interface StoredDraft {
  key: string
  /** When the first page was taken; also the date inside the PDF and its file name. */
  createdAt: number
  updatedAt: number
  filter: ScanFilter
  pageIds: string[]
}

export interface StoredPage {
  id: string
  draftKey: string
  origin: CaptureOrigin
  source: Blob
  captureSize: Size
  frame: Size
  detected: Quad | null
  confidence: number
  quad: Quad
  rotation: Rotation
  /** Only a finished page; one still in work is straightened again when it comes back. */
  result: { blob: Blob; width: number; height: number } | null
  paperLevel: number | null
}

/** The key of a draft: who, which Mandant, which screen. Identifiers only, no names. */
export const scanDraftKey = (userId: string, mandantId: string, purpose: string) => `${userId}:${mandantId}:${purpose}`

export function draftStorageAvailable(): boolean {
  try {
    return typeof indexedDB !== 'undefined' && indexedDB !== null
  } catch {
    return false
  }
}

let opening: Promise<IDBDatabase> | null = null

function openDb(): Promise<IDBDatabase> {
  opening ??= new Promise<IDBDatabase>((resolve, reject) => {
    const request = indexedDB.open(DB_NAME, DB_VERSION)
    request.onupgradeneeded = () => {
      const db = request.result
      if (!db.objectStoreNames.contains(DRAFTS)) db.createObjectStore(DRAFTS, { keyPath: 'key' })
      if (!db.objectStoreNames.contains(PAGES)) db.createObjectStore(PAGES, { keyPath: 'id' }).createIndex(BY_DRAFT, 'draftKey')
    }
    request.onsuccess = () => {
      const db = request.result
      // Another tab with a newer version of the application: give way instead of blocking it.
      db.onversionchange = () => {
        db.close()
        opening = null
      }
      resolve(db)
    }
    request.onerror = () => reject(request.error ?? new Error('IndexedDB could not be opened.'))
    request.onblocked = () => reject(new Error('IndexedDB is blocked by another tab.'))
  }).catch((error: unknown) => {
    opening = null
    throw error
  })
  return opening
}

function done(transaction: IDBTransaction): Promise<void> {
  return new Promise((resolve, reject) => {
    transaction.oncomplete = () => resolve()
    transaction.onerror = () => reject(transaction.error ?? new Error('IndexedDB transaction failed.'))
    transaction.onabort = () => reject(transaction.error ?? new Error('IndexedDB transaction was aborted.'))
  })
}

function result<T>(request: IDBRequest<T>): Promise<T> {
  return new Promise((resolve, reject) => {
    request.onsuccess = () => resolve(request.result)
    request.onerror = () => reject(request.error ?? new Error('IndexedDB request failed.'))
  })
}

/** Deletes the pages of a draft that are not in `keep`, within an open transaction. */
function deletePagesOf(pages: IDBObjectStore, key: string, keep: ReadonlySet<string>) {
  const cursor = pages.index(BY_DRAFT).openKeyCursor(IDBKeyRange.only(key))
  cursor.onsuccess = () => {
    const current = cursor.result
    if (!current) return
    if (!keep.has(String(current.primaryKey))) pages.delete(current.primaryKey)
    current.continue()
  }
}

/**
 * The draft with its pages in their order, or null. Deletes every draft (of anyone) that is
 * older than {@link DRAFT_LIFETIME_MS} on the way.
 */
export async function loadDraft(key: string, now: number): Promise<{ draft: StoredDraft; pages: StoredPage[] } | null> {
  const db = await openDb()
  const drafts = await result(db.transaction(DRAFTS, 'readonly').objectStore(DRAFTS).getAll() as IDBRequest<StoredDraft[]>)
  const expired = drafts.filter((draft) => now - draft.updatedAt > DRAFT_LIFETIME_MS)
  if (expired.length > 0) {
    const cleanup = db.transaction([DRAFTS, PAGES], 'readwrite')
    for (const draft of expired) {
      cleanup.objectStore(DRAFTS).delete(draft.key)
      deletePagesOf(cleanup.objectStore(PAGES), draft.key, new Set())
    }
    await done(cleanup)
  }
  const draft = drafts.find((candidate) => candidate.key === key && !expired.includes(candidate))
  if (!draft || draft.pageIds.length === 0) return null
  const stored = await result(db.transaction(PAGES, 'readonly').objectStore(PAGES).index(BY_DRAFT).getAll(IDBKeyRange.only(key)) as IDBRequest<StoredPage[]>)
  const byId = new Map(stored.map((page) => [page.id, page]))
  const pages = draft.pageIds.map((id) => byId.get(id)).filter((page): page is StoredPage => page !== undefined)
  return pages.length > 0 ? { draft, pages } : null
}

/**
 * Writes the draft: its order and settings, the pages that changed since the last write, and
 * removes pages it no longer holds. An empty draft is deleted. Rejects when the browser's
 * storage is full (QuotaExceededError); the caller then warns before leaving instead.
 */
export async function saveDraft(draft: StoredDraft, changed: readonly StoredPage[]): Promise<void> {
  const db = await openDb()
  const transaction = db.transaction([DRAFTS, PAGES], 'readwrite')
  const pages = transaction.objectStore(PAGES)
  if (draft.pageIds.length === 0) transaction.objectStore(DRAFTS).delete(draft.key)
  else transaction.objectStore(DRAFTS).put(draft)
  for (const page of changed) pages.put(page)
  deletePagesOf(pages, draft.key, new Set(draft.pageIds))
  await done(transaction)
}

export async function deleteDraft(key: string): Promise<void> {
  const db = await openDb()
  const transaction = db.transaction([DRAFTS, PAGES], 'readwrite')
  transaction.objectStore(DRAFTS).delete(key)
  deletePagesOf(transaction.objectStore(PAGES), key, new Set())
  await done(transaction)
}
