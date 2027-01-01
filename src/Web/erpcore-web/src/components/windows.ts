/**
 * The open-windows list (UI redesign v1): what was opened since sign-in. There are two kinds of window. A screen has one window,
 * so a screen that several sections lead to (Products) has one tab. A document has a window of its own, beside the list it was
 * opened from (decision 175). A window stays mounted until it is closed (GH #477), so switching away and back finds it as it was.
 */
import type { DocumentKind } from '../inventory/api'
import type { NavItem } from '../navigation'

/**
 * `openingFile` is the loader of opening stock from a file: a new document's window that stores several. `supplierAccount`, what
 * one supplier is owed, and the cards of customers, suppliers and products are no documents but have windows of their own the
 * same way.
 */
export type DocumentType =
  | 'invoice'
  | 'credit_note'
  | 'order'
  | DocumentKind
  | 'count'
  | 'openingFile'
  | 'priceDocument'
  | 'supplierAccount'
  | CardType

/** A catalog record with a card of its own. */
export type CardType = 'customer' | 'supplier' | 'product'

export const isCard = (type: DocumentType): type is CardType => type === 'customer' || type === 'supplier' || type === 'product'

/** What a document window is opened with: a stored document, or a new one. */
export type DocumentOpening = Opening & {
  /** A new sale or opening stock that goes on with what was kept on the device. */
  kept?: string
}

type Opening =
  | { type: DocumentType; id: string }
  /** A receipt or a transfer that is saved and not posted. */
  | { type: 'receipt' | 'transfer'; id: string; draft: true }
  | { type: 'invoice' | 'priceDocument'; id: null; copyOf?: string }
  | { type: 'order' | DocumentKind | 'count' | 'openingFile'; id: null }
  /** A return being made for an invoice. */
  | { type: 'credit_note'; id: null; returnOf: string }
  /** A new card, empty in the list's group or with another record's values. */
  | { type: CardType; id: null; copyOf?: string; group?: string }

/** What the document in a window says of itself, for its tab and its row in the list of windows. */
export type DocumentName = {
  number?: string | null
  /** Who it is with. */
  party?: string
  /** Its date as the company writes dates. */
  date?: string
  /** Stored for good: a posted document that has no number is not called a draft. */
  posted?: boolean
}

export type DocumentWindow = {
  type: DocumentType
  /** How the window was opened. The form reads this, so it never changes while the window is open. */
  opening: DocumentOpening
  /** The stored document the window shows now; null until a new one is saved. */
  id: string | null
  /** The window it was opened from, where closing it goes back to; null for Home. */
  opener: string | null
  /** Tells two new documents of one type apart: "New invoice 2". */
  serial: number
  name: DocumentName
}

export type OpenWindow = {
  key: string
  sectionId: string | null
  itemId: string
  /** The record the window was opened on; `n` tells one opening from the next, so each starts a fresh page. */
  record?: { id: string; n: number }
  /** Set for a document's own window. */
  document?: DocumentWindow
  /** Opened from a line of the start list, or from a window that was: it has the way back to the list. */
  fromStart?: boolean
}

/**
 * The window of a menu item, or undefined for an item with no screen, for an item the member may not see (`items` is the visible
 * menu) and for Home, which has its own fixed tab.
 */
export function windowKey(items: readonly NavItem[], itemId: string | null): string | undefined {
  const dest = items.find((candidate) => candidate.id === itemId)?.dest
  return dest && [dest.view, dest.entity, dest.tab, dest.settingsTab].join(':')
}

/**
 * The windows whose item the member may see. A window of a hidden item is ignored, not closed: it stays in the list and comes back
 * if the item does.
 */
export function visibleWindows(windows: OpenWindow[], items: readonly NavItem[]): OpenWindow[] {
  return windows.filter((open) => items.some((candidate) => candidate.id === open.itemId && candidate.dest !== undefined))
}

/** The list with the item's window in it: added at the end, or kept in its place and pointed at the menu it was opened from. */
export function withWindow(
  windows: OpenWindow[],
  items: readonly NavItem[],
  sectionId: string | null,
  itemId: string | null,
  recordId?: string,
): OpenWindow[] {
  const key = windowKey(items, itemId)
  if (key === undefined || itemId === null) return windows
  const existing = windows.find((open) => open.key === key)
  const record = recordId === undefined ? existing?.record : { id: recordId, n: (existing?.record?.n ?? 0) + 1 }
  const next = { key, sectionId, itemId, record, fromStart: existing?.fromStart }
  return existing ? windows.map((open) => (open === existing ? next : open)) : [...windows, next]
}

/** The window that already shows the stored document, whatever opened it. */
export function documentWindow(windows: OpenWindow[], type: DocumentType, id: string): OpenWindow | undefined {
  return windows.find((open) => open.document?.type === type && open.document.id === id)
}

/** The smallest number not taken by another new document of the type that is still open. */
export function freeSerial(windows: OpenWindow[], type: DocumentType): number {
  const taken = new Set(windows.flatMap((open) => (open.document?.type === type && open.document.id === null ? [open.document.serial] : [])))
  let serial = 1
  while (taken.has(serial)) serial++
  return serial
}

/**
 * Where to go when the window on screen closes: a document goes back to the window it was opened from; anything else, or a
 * document whose opener is gone, to the window before it. Undefined is Home.
 */
export function afterClosing(windows: OpenWindow[], closed: OpenWindow): OpenWindow | undefined {
  if (closed.document) {
    const { opener } = closed.document
    if (opener === null) return undefined
    const back = windows.find((open) => open.key === opener)
    if (back) return back
  }
  return windows[windows.findIndex((open) => open.key === closed.key) - 1]
}
