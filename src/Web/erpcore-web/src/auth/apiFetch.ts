import { reportApiFailure } from '../pwa'
import { readProblemBody } from './problem'
import { readCookie } from './session'
import { assertSession, endSession, holdSession, SessionError, sessionHeld, sessionOwner } from './sessionHold'

const SAFE_METHODS = new Set(['GET', 'HEAD', 'OPTIONS', 'TRACE'])

const writeListeners = new Set<(path: string) => void>()

/** Told the path of every request that may change data and was accepted. Returns the way to stop listening. */
export function subscribeWrites(listener: (path: string) => void): () => void {
  writeListeners.add(listener)
  return () => void writeListeners.delete(listener)
}

/**
 * A 403 the host explained: its problem title (or a default), and its `code` so a page can word it in the app language. `traceId`
 * is the 32 hex digits of the answer's trace, when it sent a valid one: what support looks a refusal up by. `body` is the
 * whole problem, for a refusal that lists what is wrong.
 */
export class ForbiddenError extends Error {
  readonly code: string | undefined
  readonly traceId: string | undefined
  readonly body: Record<string, unknown> | null

  constructor(message: string, code?: string, traceId?: string, body: Record<string, unknown> | null = null) {
    super(message)
    this.name = 'ForbiddenError'
    this.code = code
    this.traceId = traceId
    this.body = body
  }
}

/**
 * Asks who is signed in for a request that has written nothing: one not sent yet, or refused for its antiforgery token. A check
 * that fails is marked, not replaced, because a `TypeError` reads as "no answer" elsewhere and may then mean a lost save.
 */
async function assertBeforeWrite(): Promise<void> {
  try {
    await assertSession()
  } catch (cause) {
    if (cause instanceof Error) Object.assign(cause, { notSent: true })
    throw cause
  }
}

/** Whether the request failed on the session check, so nothing was written. */
export const wasNotSent = (cause: unknown) => cause instanceof Error && 'notSent' in cause

/**
 * `fetch` for the API: same-origin credentials, the antiforgery header on anything that changes data, and a login redirect when the
 * session is gone (held back over unsaved work). Nothing that changes data leaves for another company or user than the
 * page's. A caller only has to handle its own failures.
 */
export async function apiFetch(input: string, init: RequestInit = {}): Promise<Response> {
  const method = (init.method ?? 'GET').toUpperCase()
  const headers = new Headers(init.headers)
  const write = !SAFE_METHODS.has(method)
  // `/bff/` is how a session is changed or ended, so it is never held back. A write asks who is signed in first; a read only while
  // the page is held, so that it still leaves in the caller's own tick. Read the cookie only after: the check renews it.
  if (!input.startsWith('/bff/') && (sessionHeld() || (write && sessionOwner()))) await assertBeforeWrite()
  if (write) {
    const token = readCookie('XSRF-TOKEN')
    if (token) headers.set('X-XSRF-TOKEN', token)
  }

  const response = await fetch(input, { ...init, method, headers, credentials: 'same-origin' })
  if (response.status === 401) {
    endSession('ended')
    throw new SessionError('Not signed in')
  }

  if (response.status === 403) {
    const problem = await readProblemBody(response, 'Access denied')
    // The company this session worked for is gone: signing in again picks another one the user still belongs to.
    if (problem.code === 'tenancy.membership_inactive') {
      endSession('company')
    }

    throw new ForbiddenError(problem.title, problem.code, problem.traceId, problem.body)
  }

  // The host checks the antiforgery token before authorization: a save on a session that has ended is this 400, not a 401.
  if (response.status === 400 && !input.startsWith('/bff/')) {
    const problem = (await response.clone().json().catch(() => null)) as { code?: string } | null
    if (problem?.code === 'bff.antiforgery') {
      holdSession()
      await assertBeforeWrite()
    }
  }

  // A 4xx or 5xx the page does not explain may mean it is talking to a newer server than the bundle it runs: the
  // watcher compares build ids and offers a reload. It never blocks the caller's own error handling.
  reportApiFailure(response.status)
  if (write && response.ok && !input.startsWith('/bff/')) writeListeners.forEach((listener) => listener(input))

  return response
}
