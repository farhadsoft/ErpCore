import { reportApiFailure } from '../pwa'
import { readProblemBody } from './problem'
import { readCookie } from './session'
import { assertSession, endSession, holdSession, SessionError, sessionHeld, sessionOwner } from './sessionHold'

const SAFE_METHODS = new Set(['GET', 'HEAD', 'OPTIONS', 'TRACE'])

/**
 * A 403 the host explained: its problem title (or a default), and its `code` so a page can word it in the app language. `traceId`
 * is the 32 hex digits of the answer's trace, when it sent a valid one: what support looks a refusal up by.
 */
export class ForbiddenError extends Error {
  readonly code: string | undefined
  readonly traceId: string | undefined

  constructor(message: string, code?: string, traceId?: string) {
    super(message)
    this.name = 'ForbiddenError'
    this.code = code
    this.traceId = traceId
  }
}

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
  if (!input.startsWith('/bff/') && (sessionHeld() || (write && sessionOwner()))) await assertSession()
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

    throw new ForbiddenError(problem.title, problem.code, problem.traceId)
  }

  // The host checks the antiforgery token before authorization: a save on a session that has ended is this 400, not a 401.
  if (response.status === 400 && !input.startsWith('/bff/')) {
    const problem = (await response.clone().json().catch(() => null)) as { code?: string } | null
    if (problem?.code === 'bff.antiforgery') {
      holdSession()
      await assertSession()
    }
  }

  // A 4xx or 5xx the page does not explain may mean it is talking to a newer server than the bundle it runs: the
  // watcher compares build ids and offers a reload. It never blocks the caller's own error handling.
  reportApiFailure(response.status)

  return response
}
