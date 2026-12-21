/**
 * The open-windows list (UI redesign v1): the screens opened since sign-in. There is one window per screen, so a screen that
 * several sections lead to (Products) has one tab. A window stays mounted until it is closed (GH #477), so switching away and
 * back finds it as it was. It remembers here where it was opened from and, after a search hit, which record it was opened on.
 */
import type { NavItem } from '../navigation'

export type OpenWindow = {
  key: string
  sectionId: string | null
  itemId: string
  /** The record the window was opened on; `n` tells one opening from the next, so each starts a fresh page. */
  record?: { id: string; n: number }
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
  const next = { key, sectionId, itemId, record }
  return existing ? windows.map((open) => (open === existing ? next : open)) : [...windows, next]
}
