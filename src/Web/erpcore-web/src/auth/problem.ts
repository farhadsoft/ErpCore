/**
 * What the web takes from a failed response, and nothing else (ERPCO-189 PR 2, plan 375 G3, rules S1, S3, S7, S8).
 *
 * A problem body is read for its `title` (a 4xx only), its `code` and its `traceId`. The `detail`, `instance`, `type`, any
 * `exception`, `tracestate` and every other member stay unread, so a server that is told to show more (a Development host puts
 * the exception, its stack and the request headers into the body) shows nothing more here.
 */

/** A W3C traceparent: version 00, a 32-digit trace id, a 16-digit span id and flags, all lower case. */
const TRACEPARENT = /^00-([0-9a-f]{32})-([0-9a-f]{16})-[0-9a-f]{2}$/

/** The 32 hex digits of a valid traceparent, else undefined (an all-zero id is invalid by the W3C rule, and so is an all-zero span). */
export function traceIdOf(value: unknown): string | undefined {
  if (typeof value !== 'string') return undefined
  const match = TRACEPARENT.exec(value)
  const trace = match?.[1]
  const span = match?.[2]
  if (trace === undefined || span === undefined) return undefined
  return /^0+$/.test(trace) || /^0+$/.test(span) ? undefined : trace
}

/** A stable error code is letters, digits, dots and underscores (1 to 128); anything else is not shown (the rule of S4). */
export function codeOf(value: unknown): string | undefined {
  return typeof value === 'string' && /^[A-Za-z0-9._]{1,128}$/.test(value) ? value : undefined
}

/** What a failed response says, after the checks above. `body` is the parsed JSON object, or null for any other answer. */
export type ProblemRead = {
  status: number
  /** The server's title of a 4xx or of a coded 5xx; for an uncoded 5xx or an unreadable body, `HTTP <status>`: that title can be an exception's name. */
  title: string
  code: string | undefined
  traceId: string | undefined
  body: Record<string, unknown> | null
}

/** Reads a failed response once. A body that is not a JSON object (a proxy's HTML 502, plain text) gives no code, no id and no text. */
export async function readProblemBody(response: Response, fallbackTitle?: string): Promise<ProblemRead> {
  const json = (response.headers.get('content-type') ?? '').toLowerCase().includes('json')
  const parsed: unknown = json ? await response.json().catch(() => null) : null
  const body = typeof parsed === 'object' && parsed !== null && !Array.isArray(parsed) ? (parsed as Record<string, unknown>) : null
  const code = codeOf(body?.code)
  // A 5xx with no code is the framework's (in Development its title is the exception's type): never shown. A coded one is the server's own refusal.
  const said = (response.status < 500 || code !== undefined) && typeof body?.title === 'string' && body.title !== '' ? body.title : undefined
  return {
    status: response.status,
    title: said ?? fallbackTitle ?? `HTTP ${response.status}`,
    code,
    traceId: traceIdOf(body?.traceId),
    body,
  }
}

/** The id a failure carries (a problem, or a 403), checked again where it is shown: 32 lower-case hex digits, not all zero. */
export function traceIdOfCause(cause: unknown): string | undefined {
  const id = (cause as { traceId?: unknown } | null | undefined)?.traceId
  return typeof id === 'string' && /^[0-9a-f]{32}$/.test(id) && !/^0+$/.test(id) ? id : undefined
}
