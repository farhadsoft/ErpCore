import { hasUnsavedChanges } from '../unsaved'
import { redirectToLogin, type SessionUser } from './session'

/*
 * The page sends nothing for a session other than the one its screens were loaded for. Every tab shares the cookie, so a company
 * switch or another sign-in elsewhere would otherwise move an open form there: a write asks /bff/user first, and so does
 * the page when it gets the focus or another tab says the session changed. A session that ends over unsaved work keeps
 * the page too: the user signs in in another tab and comes back.
 */

/**
 * `ended`: nobody is signed in. `company`: the membership is gone. `switched`: the same user now works for another company.
 * `user`: somebody else is signed in.
 */
export type SessionLoss = 'ended' | 'company' | 'switched' | 'user'

/**
 * The request was not accepted for want of the right session, so it wrote nothing: the check before it refused, or the answer
 * was 401. `told` says the person has a notice, or is on the way to the login.
 */
export class SessionError extends Error {
  readonly told: boolean

  constructor(message: string, told = true) {
    super(message)
    this.name = 'SessionError'
    this.told = told
  }
}

/** Who the screens of this page were loaded for. */
let owner: SessionUser | null = null
let held = false
let notice: SessionLoss | null = null
const listeners = new Set<() => void>()

function show(next: SessionLoss | null): void {
  notice = next
  listeners.forEach((listener) => listener())
}

export function rememberSession(user: SessionUser): void {
  owner = user
}

export function sessionOwner(): SessionUser | null {
  return owner
}

export function sessionNotice(): SessionLoss | null {
  return notice
}

export function subscribeSessionNotice(listener: () => void): () => void {
  listeners.add(listener)
  return () => void listeners.delete(listener)
}

/** The user keeps the page: the question closes, and the next request asks who is signed in first. */
export function dismissSessionNotice(): void {
  show(null)
}

/** The server no longer accepts this session: go to the login, unless that would throw typed work away. */
export function endSession(loss: SessionLoss): void {
  if (!hasUnsavedChanges()) {
    redirectToLogin()
    return
  }

  held = true
  show(loss)
}

/** Makes the next check ask the host who is signed in. */
export function holdSession(): void {
  held = true
}

export function sessionHeld(): boolean {
  return held
}

function askHost(): Promise<Response> {
  return fetch('/bff/user', { credentials: 'same-origin' })
}

/** Holds the page, and tells the user, when `user` is not who it was loaded for. A match releases it. */
function compare(user: SessionUser): boolean {
  const same = user.userId === owner?.userId && user.tenantId === owner.tenantId
  held = !same
  show(same ? null : user.userId === owner?.userId ? 'switched' : 'user')
  return same
}

/** Throws unless the session is the one this page was loaded for. A successful answer also renews the antiforgery cookie. */
export async function assertSession(): Promise<void> {
  const response = await askHost()
  if (response.ok) {
    if (compare((await response.json()) as SessionUser)) return
    throw new SessionError('The signed-in company or user changed')
  }

  if (response.status === 401) endSession('ended')
  else if (response.status === 403) endSession('company')
  else throw new SessionError(`/bff/user answered ${response.status}`, false)

  throw new SessionError('Not signed in')
}

/** The check nobody waits for: it only tells. A failed or signed-out answer is left to the next request. */
export async function checkSession(): Promise<void> {
  if (!owner) return
  const response = await askHost().catch(() => null)
  // A lost membership stays said: the cookie still names that company.
  if (response?.ok && notice !== 'company') compare((await response.json()) as SessionUser)
}

/*
 * How tabs tell each other. The message carries nothing: each tab asks the host. One channel per tab, so a tab never hears itself.
 */
let channel: BroadcastChannel | null = null

function tabs(): BroadcastChannel | null {
  if (!channel && typeof BroadcastChannel !== 'undefined') channel = new BroadcastChannel('erpcore.session')
  return channel
}

/** This tab signed in or changed the company. */
export function announceSession(): void {
  tabs()?.postMessage('changed')
}

/** Checks the session when the page is looked at again, or another tab changed it. */
export function watchSession(): () => void {
  const check = () => void checkSession()
  const shown = () => {
    if (document.visibilityState === 'visible') check()
  }
  const others = tabs()
  others?.addEventListener('message', check)
  window.addEventListener('focus', check)
  document.addEventListener('visibilitychange', shown)
  return () => {
    others?.removeEventListener('message', check)
    window.removeEventListener('focus', check)
    document.removeEventListener('visibilitychange', shown)
  }
}

/** Tests only: the module outlives a test. */
export function resetSessionHold(): void {
  owner = null
  held = false
  channel?.close()
  channel = null
  show(null)
}
