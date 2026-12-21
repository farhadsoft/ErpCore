import { ALL_ITEMS, type NavItem } from '../navigation'

/*
 * Home's "most used" list (UI redesign v1), kept in this browser per user and company: how often each screen was opened, and the
 * order the user has put them in once they changed it. Only screens that exist are kept (an id the menu no longer has drops out).
 * An item the member may not see is ignored when the list is built, never deleted: it comes back with the permission (AC2-15).
 */

/** `opens`: how often each screen was opened. `pinned`: the user's own list, in their order; null while it follows `opens`. */
export type Usage = { opens: Record<string, number>; pinned: string[] | null }

export const MOST_USED_LIMIT = 8

const EMPTY: Usage = { opens: {}, pinned: null }

const keyOf = (userId?: string, tenantId?: string) => `erpcore.most-used.${tenantId ?? ''}.${userId ?? ''}`

const live = (id: string) => ALL_ITEMS.some((item) => item.id === id && item.dest !== undefined)

export function readUsage(userId?: string, tenantId?: string): Usage {
  try {
    const stored = JSON.parse(localStorage.getItem(keyOf(userId, tenantId)) ?? 'null') as Partial<Usage> | null
    if (!stored || typeof stored.opens !== 'object' || stored.opens === null) return EMPTY
    const opens = Object.fromEntries(
      Object.entries(stored.opens).filter(([id, count]) => live(id) && Number.isSafeInteger(count)),
    )
    const pinned = Array.isArray(stored.pinned) ? stored.pinned.filter((id) => typeof id === 'string' && live(id)) : null
    return { opens, pinned }
  } catch {
    // A broken or unreadable store is an empty one: the list is a convenience.
    return EMPTY
  }
}

export function saveUsage(usage: Usage, userId?: string, tenantId?: string): void {
  try {
    localStorage.setItem(keyOf(userId, tenantId), JSON.stringify(usage))
  } catch {
    // Private mode or a full store: the list is not kept.
  }
}

export function recordOpen(itemId: string, userId?: string, tenantId?: string): void {
  if (!live(itemId)) return
  const usage = readUsage(userId, tenantId)
  saveUsage({ ...usage, opens: { ...usage.opens, [itemId]: (usage.opens[itemId] ?? 0) + 1 } }, userId, tenantId)
}

/**
 * The ids on the list: the user's own, or the most opened, the earlier in the menu first among equals. A screen that sits in two
 * sections (Products, the reports) is one row: its opens add up, and it is listed where it was opened from most. `items` is the
 * member's visible menu: an entry of an item outside it is left out.
 */
export function mostUsed(usage: Usage, items: readonly NavItem[]): string[] {
  const visible = new Set(items.filter((item) => item.dest !== undefined).map((item) => item.id))
  if (usage.pinned) return usage.pinned.filter((id) => visible.has(id))

  const screens = new Map<string, { id: string; opens: number; total: number }>()
  for (const { id, label } of items) {
    const opens = usage.opens[id] ?? 0
    if (opens === 0) continue
    const screen = screens.get(label)
    if (!screen) screens.set(label, { id, opens, total: opens })
    else screens.set(label, { ...(opens > screen.opens ? { id, opens } : screen), total: screen.total + opens })
  }

  return [...screens.values()]
    .sort((a, b) => b.total - a.total)
    .slice(0, MOST_USED_LIMIT)
    .map((screen) => screen.id)
}

/** The user's own list after a change: the visible ids as they now stand, then the entries of items the member may not see (kept). */
export function pinnedWith(listed: string[], usage: Usage, items: readonly NavItem[]): string[] {
  const visible = new Set(items.map((item) => item.id))
  return [...listed, ...(usage.pinned ?? []).filter((id) => !visible.has(id))]
}
