import { apiFetch } from '../auth/apiFetch'
import { getJson, PAGE_SIZE, withQuery, type Warehouse } from '../journal/api'
import type { PeriodRange } from '../journal/period'
import type { JournalPage } from '../journal/useJournal'
import { jsonRequest, readJson } from '../metadata/api'

/**
 * Stock counts and warehouse writes. Quantities stay the decimal strings of the wire; the API decides who may read
 * (`inventory.read`) and write (`inventory.write`).
 */

export type CountStatus = 'draft' | 'posted'

export type CountSummary = {
  id: string
  warehouseId: string
  status: CountStatus
  createdAt: string
  lineCount: number
  /** Given when the count is posted; a draft and a count posted before numbering have none. */
  number?: string | null
  documentDate?: string | null
}

export type CountLine = {
  productId: string
  countedQuantity: string
  /** Both are written when the count is posted. */
  expectedQuantity: string | null
  difference: string | null
}

export type Count = {
  id: string
  warehouseId: string
  status: CountStatus
  lines: CountLine[]
  number?: string | null
  documentDate?: string | null
}

export type CountLineInput = { productId: string; countedQuantity: string }

/** One page of counts, newest first; the start of the next page comes in the `Next-Cursor` header. */
export async function listCounts(
  range: PeriodRange,
  status: string,
  warehouseId: string,
  cursor: string | null,
  signal: AbortSignal,
): Promise<JournalPage<CountSummary>> {
  const url = withQuery('/api/inventory/counts', {
    status,
    warehouseId,
    from: range.from,
    to: range.to,
    limit: PAGE_SIZE,
    cursor,
  })
  const response = await apiFetch(url, { signal })
  return { rows: await readJson<CountSummary[]>(response), next: response.headers.get('Next-Cursor') }
}

export async function getCount(id: string, signal: AbortSignal): Promise<Count> {
  return readJson<Count>(await apiFetch(`/api/inventory/counts/${id}`, { signal }))
}

/**
 * The count as the server holds it now, for after a post whose answer was lost or failed: posting a count carries no
 * idempotency key, so the only safe retry is to look first. Bounded like the writes, so it never waits forever either.
 */
export function reloadCount(id: string): Promise<Count> {
  return withTimeout((signal) => getCount(id, signal))
}

/** Starts a draft count. The `Idempotency-Key` makes a retry after a lost answer replay the same draft instead of a second one. */
export async function createCount(warehouseId: string, lines: CountLineInput[], idempotencyKey: string): Promise<Count> {
  const request = jsonRequest({ warehouseId, lines }, 'POST')
  return withTimeout(async (signal) =>
    readJson<Count>(
      await apiFetch('/api/inventory/counts', {
        ...request,
        headers: { ...request.headers, 'Idempotency-Key': idempotencyKey },
        signal,
      }),
    ),
  )
}

/** Replaces a draft's lines; the warehouse of a count never changes. */
export async function setCountLines(id: string, lines: CountLineInput[]): Promise<Count> {
  return withTimeout(async (signal) =>
    readJson<Count>(await apiFetch(`/api/inventory/counts/${id}/lines`, { ...jsonRequest(lines, 'PUT'), signal })),
  )
}

export async function postCount(id: string): Promise<Count> {
  return withTimeout(async (signal) =>
    readJson<Count>(await apiFetch(`/api/inventory/counts/${id}/post`, { method: 'POST', signal })),
  )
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

/** How long a posting may stay out. The server answers in well under a second; past this the answer is "unknown", not "failed". */
export const POST_TIMEOUT_MS = 30_000

/**
 * Runs a write that must not wait forever: with no answer within `POST_TIMEOUT_MS` the request is aborted, the caller's
 * catch sees the abort and says the outcome is unknown. A stock posting and `createCount` carry an idempotency key, so
 * their retry is safe; `setCountLines` is a PUT that replaces the lines, so repeating it is harmless; posting a count has
 * no key, which is why its caller looks the count up again before it says anything (`reloadCount`).
 */
async function withTimeout<T>(run: (signal: AbortSignal) => Promise<T>): Promise<T> {
  const controller = new AbortController()
  const timer = setTimeout(() => controller.abort(), POST_TIMEOUT_MS)
  try {
    return await run(controller.signal)
  } finally {
    clearTimeout(timer)
  }
}

/**
 * What the post says about the new document. An answer the server replays from before numbering has none of the first
 * three. `movements` come in line order; a transfer's line has two, the outgoing one first. A server that does not show
 * costs to this user leaves them out.
 */
export type PostedStock = {
  number?: string | null
  documentDate?: string | null
  warnings?: string[]
  movements: { quantity: string; unitCost?: string | null; totalCost?: { amount: string } | null }[]
}

/** Posts stock at once: there is no draft, and nothing can be changed afterwards. */
export async function postStock(kind: PostingKind, input: PostingInput, idempotencyKey: string): Promise<PostedStock> {
  const request = jsonRequest(input, 'POST')
  return withTimeout(async (signal) =>
    readJson<PostedStock>(
      await apiFetch(`/api/inventory/${kind}s`, {
        ...request,
        headers: { ...request.headers, 'Idempotency-Key': idempotencyKey },
        signal,
      }),
    ),
  )
}

/*
 * The stored receipts, issues and transfers (GH #772, plan r3.1 PR C). A count has its own list above.
 */

export type StockDocumentHeader = {
  id: string
  /** `legacy` is an old document whose movements do not tell its kind; no journal asks for it. */
  kind: PostingKind | 'legacy'
  /** Null on a document posted before numbering. */
  number: string | null
  documentDate: string
  status: 'posted' | 'draft'
  warehouseId: string
  /** A transfer's destination. */
  targetWarehouseId: string | null
  comment?: string | null
}

export type StockDocumentRow = StockDocumentHeader & { lineCount: number; hasZeroCost?: boolean }

/** The costs are left out when the server does not show them to this user; the screen then has no cost columns. */
export type StockDocumentLine = {
  lineNo: number
  productId: string
  quantity: string
  unitCost?: string | null
  totalCost?: { amount: string; currency: string } | null
}

export type StockDocument = StockDocumentHeader & { lines: StockDocumentLine[] }

export async function listStockDocuments(
  kind: PostingKind,
  range: PeriodRange,
  warehouseId: string,
  cursor: string | null,
  signal: AbortSignal,
): Promise<JournalPage<StockDocumentRow>> {
  const page = await getJson<{ items: StockDocumentRow[]; nextCursor: string | null }>(
    withQuery('/api/inventory/documents', {
      kind,
      limit: PAGE_SIZE,
      cursor,
      from: range.from,
      to: range.to,
      warehouseId,
    }),
    signal,
  )
  return { rows: page.items, next: page.nextCursor }
}

export function getStockDocument(id: string, signal: AbortSignal): Promise<StockDocument> {
  return getJson<StockDocument>(`/api/inventory/documents/${id}`, signal)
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
