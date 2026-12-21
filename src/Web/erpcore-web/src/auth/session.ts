/**
 * The host keeps the tokens: the browser holds an HttpOnly cookie and this module never sees one. It only asks the host who is
 * signed in, and sends the browser to the login when nobody is.
 */

export interface SessionUser {
  userId: string
  email: string
  tenantId: string | null
  /** The member's permissions in that company, `*` standing for all of them. They only hide controls: the host checks every call. */
  permissions: string[]
}

export function can(user: SessionUser | null, permission: string): boolean {
  // Absent when an older host answers: nothing is offered, and nothing breaks.
  const granted = user?.permissions ?? []
  return granted.includes('*') || granted.includes(permission)
}

export function loginUrl(returnTo: string = location.pathname + location.search): string {
  return `/bff/login?returnUrl=${encodeURIComponent(returnTo)}`
}

export function redirectToLogin(returnTo?: string): void {
  location.assign(loginUrl(returnTo))
}

/** Who is signed in, or `null` when the host answers 401. */
export async function getUser(): Promise<SessionUser | null> {
  const response = await fetch('/bff/user', { credentials: 'same-origin' })
  if (response.status === 401) return null
  if (!response.ok) throw new Error(`/bff/user answered ${response.status}`)
  return (await response.json()) as SessionUser
}

export function readCookie(name: string): string | null {
  const prefix = `${name}=`
  for (const part of document.cookie.split('; ')) {
    if (part.startsWith(prefix)) return decodeURIComponent(part.slice(prefix.length))
  }
  return null
}
