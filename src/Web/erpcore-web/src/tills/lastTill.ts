import type { SessionUser } from '../auth/session'

/*
 * The till last chosen on this device, kept for each signed-in user and company (ERPCO-940). An empty text means all of them,
 * or that none was ever chosen.
 */

const keyOf = (user: SessionUser) => `erpcore.till.${user.userId}.${user.tenantId ?? ''}`

export function lastTill(user: SessionUser | null | undefined): string {
  if (!user) return ''
  try {
    return localStorage.getItem(keyOf(user)) ?? ''
  } catch {
    return ''
  }
}

export function rememberTill(user: SessionUser | null | undefined, id: string): void {
  if (!user) return
  try {
    if (id) localStorage.setItem(keyOf(user), id)
    else localStorage.removeItem(keyOf(user))
  } catch {
    // Storage is blocked or full: the next visit starts on all tills, as before.
  }
}
