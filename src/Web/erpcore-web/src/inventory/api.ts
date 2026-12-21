import { apiFetch } from '../auth/apiFetch'
import { getJson, withQuery, type Warehouse } from '../journal/api'
import type { PeriodRange } from '../journal/period'
import { jsonRequest, readJson } from '../metadata/api'

/**
 * Stock counts and warehouse writes. Quantities stay the decimal strings of the wire; the API decides who may read
 * (`inventory.read`) and write (`inventory.write`).
 */

/** The count list has no paging: one answer carries at most this many, newest first. */
export const COUNT_LIMIT = 500

export type CountStatus = 'draft' | 'posted'

export type CountSummary = {
  id: string
  warehouseId: string
  status: CountStatus
  createdAt: string
  lineCount: number
}

export type CountLine = {
  productId: string
  countedQuantity: string
  /** Both are written when the count is posted. */
  expectedQuantity: string | null
  difference: string | null
}

export type Count = { id: string; warehouseId: string; status: CountStatus; lines: CountLine[] }

export type CountLineInput = { productId: string; countedQuantity: string }

export function listCounts(
  range: PeriodRange,
  status: string,
  warehouseId: string,
  signal: AbortSignal,
): Promise<CountSummary[]> {
  return getJson<CountSummary[]>(
    withQuery('/api/inventory/counts', { status, warehouseId, from: range.from, to: range.to }),
    signal,
  )
}

export async function getCount(id: string, signal: AbortSignal): Promise<Count> {
  return readJson<Count>(await apiFetch(`/api/inventory/counts/${id}`, { signal }))
}

/** Starts a draft count. The `Idempotency-Key` makes a retry after a lost answer replay the same draft instead of a second one. */
export async function createCount(warehouseId: string, lines: CountLineInput[], idempotencyKey: string): Promise<Count> {
  const request = jsonRequest({ warehouseId, lines }, 'POST')
  return readJson<Count>(
    await apiFetch('/api/inventory/counts', {
      ...request,
      headers: { ...request.headers, 'Idempotency-Key': idempotencyKey },
    }),
  )
}

/** Replaces a draft's lines; the warehouse of a count never changes. */
export async function setCountLines(id: string, lines: CountLineInput[]): Promise<Count> {
  return readJson<Count>(await apiFetch(`/api/inventory/counts/${id}/lines`, jsonRequest(lines, 'PUT')))
}

export async function postCount(id: string): Promise<Count> {
  return readJson<Count>(await apiFetch(`/api/inventory/counts/${id}/post`, { method: 'POST' }))
}

export type PostingKind = 'receipt' | 'issue' | 'transfer'

/** A posting as the API takes it; a unit cost belongs to a receipt only and is without VAT. */
export type PostingInput = {
  warehouseId: string
  targetWarehouseId: string | null
  lines: { productId: string; quantity: string; unitCost: string | null }[]
  /** The document's own key: the server records it once. */
  sourceKey: string
}

/** Posts stock at once: there is no draft, and nothing can be changed afterwards. */
export async function postStock(kind: PostingKind, input: PostingInput, idempotencyKey: string): Promise<void> {
  const request = jsonRequest(input, 'POST')
  await readJson(
    await apiFetch(`/api/inventory/${kind}s`, {
      ...request,
      headers: { ...request.headers, 'Idempotency-Key': idempotencyKey },
    }),
  )
}

export type WarehouseInput = { code: string; name: string; isActive: boolean }

/** A null id creates; otherwise the warehouse is updated (it is deactivated, never deleted). */
export async function saveWarehouse(id: string | null, input: WarehouseInput): Promise<Warehouse> {
  return readJson<Warehouse>(
    await apiFetch(
      id ? `/api/inventory/warehouses/${id}` : '/api/inventory/warehouses',
      jsonRequest(input, id ? 'PUT' : 'POST'),
    ),
  )
}
