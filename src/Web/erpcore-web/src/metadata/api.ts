import { apiFetch } from '../auth/apiFetch'
import { readProblemBody } from '../auth/problem'
import type { EntityDefinition, FieldErrors, FieldRules, RecordPage, RecordView } from './types'

/** What an `inventory.insufficient_stock` refusal says about itself; the quantities are the wire's decimal strings. */
export interface StockShortage {
  productCode: string
  productName: string
  available: string
  requested: string
}

/** The shortage a problem body carries, or undefined when it is another problem or a fact is missing. */
export function shortageOf(body: unknown): StockShortage | undefined {
  const facts = body as Partial<Record<keyof StockShortage | 'code', unknown>> | null
  if (facts?.code !== 'inventory.insufficient_stock') return undefined
  const { productCode, productName, available, requested } = facts
  return typeof productCode === 'string' &&
    typeof productName === 'string' &&
    typeof available === 'string' &&
    typeof requested === 'string'
    ? { productCode, productName, available, requested }
    : undefined
}

/** A bound an `inventory.posting_invalid` refusal names: the rule broken and its maximum, as the wire's decimal text. */
export interface InputLimit {
  rule: 'source_key_length' | 'line_count' | 'amount_range' | string
  max: string
}

/** The limit a problem body carries, or undefined when it names none. */
export function limitOf(body: unknown): InputLimit | undefined {
  const limit = (body as { limit?: Partial<Record<keyof InputLimit, unknown>> } | null)?.limit
  return typeof limit?.rule === 'string' && typeof limit.max === 'string' ? { rule: limit.rule, max: limit.max } : undefined
}

/** A failed metadata call: the problem's status and code, and the messages that belong to single fields. */
export class ProblemError extends Error {
  readonly status: number
  readonly code: string | undefined
  readonly errors: FieldErrors
  readonly shortage: StockShortage | undefined
  readonly rules: FieldRules
  readonly limit: InputLimit | undefined
  /** The 32 hex digits of the answer's trace, when the host sent a valid one (what support looks a failure up by). */
  readonly traceId: string | undefined

  constructor(
    status: number,
    title: string,
    code: string | undefined,
    errors: FieldErrors,
    shortage?: StockShortage,
    rules: FieldRules = {},
    limit?: InputLimit,
    traceId?: string,
  ) {
    super(title)
    this.name = 'ProblemError'
    this.status = status
    this.code = code
    this.errors = errors
    this.shortage = shortage
    this.rules = rules
    this.limit = limit
    this.traceId = traceId
  }
}

export interface ListQuery {
  where?: unknown[]
  /** Searches every filterable text field. */
  q?: string
  sort?: string
  cursor?: string | null
  limit?: number
  signal?: AbortSignal
}

export function jsonRequest(body: unknown, method: string, signal?: AbortSignal): RequestInit {
  return {
    method,
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
    signal,
  }
}

/**
 * The one reader of a failed response for every API file: the problem's status, code, field messages, facts and trace id, and
 * nothing else of the body (see `auth/problem.ts`).
 */
export async function readProblem(response: Response): Promise<ProblemError> {
  const { status, title, code, traceId, body } = await readProblemBody(response)
  const errors = status < 500 && typeof body?.errors === 'object' && body.errors !== null ? (body.errors as FieldErrors) : {}
  const fieldRules = typeof body?.fieldRules === 'object' && body.fieldRules !== null ? (body.fieldRules as FieldRules) : {}
  return new ProblemError(status, title, code, errors, shortageOf(body), fieldRules, limitOf(body), traceId)
}

export async function readJson<T>(response: Response): Promise<T> {
  if (!response.ok) throw await readProblem(response)
  return (await response.json()) as T
}

export async function getDefinition(entity: string, signal?: AbortSignal): Promise<EntityDefinition> {
  return readJson<EntityDefinition>(await apiFetch(`/api/metadata/entities/${entity}`, { signal }))
}

export async function listRecords(entity: string, query: ListQuery = {}): Promise<RecordPage> {
  const params = new URLSearchParams()
  if (query.where?.length) params.set('where', JSON.stringify(query.where))
  if (query.q) params.set('q', query.q)
  if (query.sort) params.set('sort', query.sort)
  if (query.cursor) params.set('cursor', query.cursor)
  params.set('limit', String(query.limit ?? 25))
  return readJson<RecordPage>(
    await apiFetch(`/api/metadata/records/${entity}?${params.toString()}`, { signal: query.signal }),
  )
}

export async function getRecord(entity: string, id: string, signal?: AbortSignal): Promise<RecordView> {
  return readJson<RecordView>(await apiFetch(`/api/metadata/records/${entity}/${id}`, { signal }))
}

/** Sets or removes a product's deletion mark; `isActive` is not touched. */
export async function setProductDeletionMark(id: string, marked: boolean): Promise<void> {
  const action = marked ? 'mark-for-deletion' : 'unmark-for-deletion'
  const response = await apiFetch(`/api/catalog/products/${id}/${action}`, { method: 'POST' })
  if (!response.ok) throw await readProblem(response)
}

export async function createRecord(
  entity: string,
  data: Record<string, unknown>,
  signal?: AbortSignal,
): Promise<RecordView> {
  return readJson<RecordView>(
    await apiFetch(`/api/metadata/records/${entity}`, jsonRequest({ data }, 'POST', signal)),
  )
}

export async function updateRecord(
  entity: string,
  id: string,
  version: number,
  data: Record<string, unknown>,
  signal?: AbortSignal,
): Promise<RecordView> {
  return readJson<RecordView>(
    await apiFetch(`/api/metadata/records/${entity}/${id}`, jsonRequest({ version, data }, 'PUT', signal)),
  )
}
