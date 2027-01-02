import { apiFetch } from '../auth/apiFetch'
import { getJson, PAGE_SIZE, withQuery, type Warehouse, type WarehouseKind } from '../journal/api'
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
  /** Who counted, named when the count is posted (ERPCO-548). */
  employeeId?: string | null
  employeeName?: string | null
}

export type CountLine = {
  productId: string
  /** The series counted, for a product kept by series; none for its stock without one. */
  characteristicId?: string | null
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
  employeeId?: string | null
  employeeName?: string | null
  /** Sent back with a save and with the post, so neither acts on a count that was changed meanwhile. */
  version: number
}

/** `recounted` makes the server read the book quantity of this line again; it is sent once, never kept in the draft. */
export type CountLineInput = {
  productId: string
  characteristicId?: string
  /** A new series, by name; the answer gives its id. */
  characteristic?: string
  countedQuantity: string
  recounted?: boolean
}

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

export type UnpostedSales = {
  /** How many there are; `documents` holds only the newest of them. */
  total: number
  documents: {
    id: string
    kind: 'invoice' | 'credit_note'
    issueDate: string
    customerId: string
    goods: { productId: string; quantity: string }[]
  }[]
}

/**
 * The unposted invoices and returns of the warehouse that hold one of these products (decision 148). It writes nothing: a
 * POST only because a count's list of products is too long for an address.
 */
export async function getUnpostedSales(warehouseId: string, productIds: string[], outer?: AbortSignal): Promise<UnpostedSales> {
  const request = jsonRequest({ warehouseId, productIds }, 'POST')
  return withTimeout(
    async (signal) =>
      readJson<UnpostedSales>(await apiFetch('/api/inventory/counts/unposted-documents', { ...request, signal })),
    outer,
  )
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
export async function setCountLines(id: string, lines: CountLineInput[], version?: number): Promise<Count> {
  const url = `/api/inventory/counts/${id}/lines${version === undefined ? '' : `?version=${version}`}`
  return withTimeout(async (signal) =>
    readJson<Count>(await apiFetch(url, { ...jsonRequest(lines, 'PUT'), signal })),
  )
}

export async function postCount(id: string, version: number, employeeId?: string): Promise<Count> {
  // Without a name the server takes the signed-in user's own record.
  const request = jsonRequest({ ...(employeeId && { employeeId }), version }, 'POST')
  return withTimeout(async (signal) =>
    readJson<Count>(await apiFetch(`/api/inventory/counts/${id}/post`, { ...request, signal })),
  )
}

export type PostingKind = 'receipt' | 'issue' | 'transfer'

/** A stored stock document: what is posted by the three forms above, and opening stock (ERPCO-509). */
export type DocumentKind = PostingKind | 'opening'

/** A posting as the API takes it; a unit cost belongs to a receipt only and is without VAT. */
export type PostingInput = {
  warehouseId: string
  /** A transfer's destination; opening stock has no such field. */
  targetWarehouseId?: string | null
  /** Opening stock only: the day the balances are of (yyyy-MM-dd). Every other document is dated when it is posted. */
  asOf?: string
  lines: { productId: string; quantity: string; unitCost: string | null }[]
  /** The document's own key: the server records it once. */
  sourceKey: string
  /** A receipt's date (yyyy-MM-dd); without it the server dates the document today. An issue or transfer takes none. */
  documentDate?: string
  /** A receipt only: who the goods came from. */
  supplierId?: string
  /** A receipt only: the number on the supplier's own paper, at most 64 characters. */
  supplierDocumentNumber?: string
  /** A receipt or an issue only, at most 500 characters; it cannot be changed after posting. */
  comment?: string
  /** Who the document names (ERPCO-548); without it the server takes the signed-in user's own record. */
  employeeId?: string
}

/** How long a posting may stay out. The server answers in well under a second; past this the answer is "unknown", not "failed". */
export const POST_TIMEOUT_MS = 30_000

/** How long the load of a whole file may stay out: 2,000 rows of opening stock take 25 s on a busy server (ERPCO-1115). */
export const LOAD_TIMEOUT_MS = 5 * 60_000

/**
 * Runs a write that must not wait forever: with no answer within `limit` the request is aborted, the caller's
 * catch sees the abort and says the outcome is unknown. A stock posting and `createCount` carry an idempotency key, so
 * their retry is safe; `setCountLines` replaces the lines and carries the count's version, so a repeat after a lost answer
 * is refused as stale instead of applied twice; posting a count has no key, which is why its caller looks the count up again
 * before it says anything (`reloadCount`).
 */
export async function withTimeout<T>(
  run: (signal: AbortSignal) => Promise<T>,
  outer?: AbortSignal,
  limit = POST_TIMEOUT_MS,
): Promise<T> {
  const controller = new AbortController()
  const stop = () => controller.abort()
  outer?.addEventListener('abort', stop)
  if (outer?.aborted) stop()
  const timer = setTimeout(stop, limit)
  try {
    return await run(controller.signal)
  } finally {
    clearTimeout(timer)
    outer?.removeEventListener('abort', stop)
  }
}

/**
 * What the post says about the new document. An answer the server replays from before numbering has none of the first
 * three. `movements` come in line order; a transfer's line has two, the outgoing one first. A server that does not show
 * costs to this user leaves them out.
 */
export type PostedStock = {
  documentId?: string | null
  number?: string | null
  documentDate?: string | null
  employeeName?: string | null
  warnings?: string[]
  movements: { quantity: string; unitCost?: string | null; totalCost?: { amount: string } | null }[]
}

const POST_PATHS: Record<DocumentKind, string> = {
  receipt: 'receipts',
  issue: 'issues',
  transfer: 'transfers',
  opening: 'opening-stock',
}

/** Posts stock at once, with no draft before it. Nothing can be changed afterwards. */
export async function postStock(kind: DocumentKind, input: PostingInput, idempotencyKey: string): Promise<PostedStock> {
  const request = jsonRequest(input, 'POST')
  return withTimeout(async (signal) =>
    readJson<PostedStock>(
      await apiFetch(`/api/inventory/${POST_PATHS[kind]}`, {
        ...request,
        headers: { ...request.headers, 'Idempotency-Key': idempotencyKey },
        signal,
      }),
    ),
  )
}

/** The two documents that can be saved before they are posted (ERPCO-832). */
export type DraftKind = 'receipt' | 'transfer'

export const keepsDrafts = (kind: DocumentKind): kind is DraftKind => kind === 'receipt' || kind === 'transfer'

/** A saved document that is not in stock yet: it has no number. */
export type StockDraftRow = {
  id: string
  kind: DraftKind
  warehouseId: string
  targetWarehouseId: string | null
  supplierName?: string | null
  /** The date chosen for a receipt, else the company's date of the last save. */
  savedOn: string
  ageDays: number
  /** Older than a month: the journal names its age. Nothing removes it by itself. */
  old: boolean
  employeeId?: string | null
  employeeName?: string | null
  deletionMarked: boolean
  version: number
  lineCount: number
  /** Left out for a transfer and for a user who may not see costs. */
  totalCost?: { amount: string; currency: string } | null
}

export type StockDraftLine = {
  id: string
  productId: string
  quantity: string | null
  /** Left out for a user who may not see costs; `costTyped` then says whether there is one. */
  unitCost?: string | null
  costTyped: boolean
  stateId?: string | null
  characteristicId?: string | null
  /** The name of a series that is made when the draft is posted. */
  characteristic?: string | null
}

export type StockDraft = StockDraftRow & {
  supplierId?: string | null
  supplierDocumentNumber?: string | null
  comment?: string | null
  lines: StockDraftLine[]
}

/** A line sent with its `id`, the same product and no cost keeps the cost this user may not see. */
export type StockDraftLineInput = {
  id?: string
  productId: string
  quantity: string | null
  unitCost: string | null
  stateId?: string
  characteristicId?: string
  characteristic?: string
}

export type StockDraftInput = {
  kind: DraftKind
  warehouseId: string
  targetWarehouseId: string | null
  supplierId: string | null
  supplierDocumentNumber: string | null
  comment: string | null
  employeeId: string | null
  lines: StockDraftLineInput[]
  /** A receipt's date; without it the server takes the company's today. */
  documentDate?: string
}

const DRAFTS = '/api/inventory/documents/drafts'

/**
 * The drafts a state filter leaves: those marked for deletion or those not, dated within the period. A draft's date is `savedOn`: a
 * receipt's chosen date, and for a transfer the day of its last save. The list and the month end count both read through here, so they cannot disagree.
 */
export const draftsWithin = (drafts: StockDraftRow[], marked: boolean, from?: string | null, to?: string | null): StockDraftRow[] =>
  drafts.filter((draft) => draft.deletionMarked === marked && (!from || draft.savedOn >= from) && (!to || draft.savedOn <= to))

/** Every draft of a kind, newest first; a warehouse is either side of a transfer. */
export async function listStockDrafts(kind: DraftKind, warehouseId: string, signal: AbortSignal): Promise<StockDraftRow[]> {
  const rows: StockDraftRow[] = []
  let cursor: string | null = null
  do {
    const page: { items: StockDraftRow[]; nextCursor: string | null } = await getJson(
      withQuery(DRAFTS, { kind, warehouseId, cursor: cursor ?? '', limit: String(PAGE_SIZE) }),
      signal,
    )
    rows.push(...page.items)
    cursor = page.nextCursor
  } while (cursor)
  return rows
}

export function getStockDraft(id: string, signal?: AbortSignal): Promise<StockDraft> {
  return withTimeout((inner) => getJson<StockDraft>(`${DRAFTS}/${id}`, inner), signal)
}

async function sendDraft<T>(path: string, body: unknown, method: 'POST' | 'PUT', idempotencyKey?: string): Promise<T> {
  const request = jsonRequest(body, method)
  const headers = idempotencyKey ? { ...request.headers, 'Idempotency-Key': idempotencyKey } : request.headers
  return withTimeout(async (signal) => readJson<T>(await apiFetch(`${DRAFTS}${path}`, { ...request, headers, signal })))
}

export const createStockDraft = (input: StockDraftInput, idempotencyKey: string) =>
  sendDraft<StockDraft>('', input, 'POST', idempotencyKey)

/** Replaces the draft, lines and all: the answer's lines are in the order sent, with new ids. */
export const saveStockDraft = (id: string, input: StockDraftInput, version: number) =>
  sendDraft<StockDraft>(`/${id}`, { ...input, version }, 'PUT')

export type StockDraftPost = { version: number; employeeId?: string; documentDate?: string }

/** Posts what is saved. The document keeps the draft's id. */
export const postStockDraft = (id: string, input: StockDraftPost, idempotencyKey: string) =>
  sendDraft<PostedStock>(`/${id}/post`, input, 'POST', idempotencyKey)

export const markStockDraft = (id: string, marked: boolean) =>
  sendDraft<StockDraft>(`/${id}/${marked ? 'mark' : 'unmark'}-for-deletion`, {}, 'POST')

/** Takes opening stock back by reversing movements; the document and its number stay. Answers with the cancelled document. */
export async function cancelOpeningStock(id: string, idempotencyKey: string, employeeId?: string): Promise<StockDocument> {
  const request = employeeId ? jsonRequest({ employeeId }, 'POST') : { method: 'POST', headers: {} }
  return withTimeout(async (signal) =>
    readJson<StockDocument>(
      await apiFetch(`/api/inventory/opening-stock/${id}/cancel`, {
        ...request,
        headers: { ...request.headers, 'Idempotency-Key': idempotencyKey },
        signal,
      }),
    ),
  )
}

/** Cancels a posted goods receipt: its stock and what is owed for it are taken back. Answers with the cancelled document. */
export async function cancelReceipt(id: string, reason: string, idempotencyKey: string): Promise<StockDocument> {
  const request = jsonRequest({ reason }, 'POST')
  return withTimeout(async (signal) =>
    readJson<StockDocument>(
      await apiFetch(`/api/inventory/receipts/${id}/cancel`, {
        ...request,
        headers: { ...request.headers, 'Idempotency-Key': idempotencyKey },
        signal,
      }),
    ),
  )
}

/*
 * The stored receipts, issues, transfers (GH #772, plan r3.1 PR C) and opening stock. A count has its own list above.
 */

export type StockDocumentHeader = {
  id: string
  /** `legacy` is an old document whose movements do not tell its kind; no journal asks for it. */
  kind: DocumentKind | 'legacy'
  /** Null on a document posted before numbering. */
  number: string | null
  documentDate: string
  status: 'posted' | 'draft'
  warehouseId: string
  /** A transfer's destination. */
  targetWarehouseId: string | null
  comment?: string | null
  /** Set on a cancelled opening stock document or goods receipt; its status stays `posted`. */
  cancelledAt?: string | null
  cancelledBy?: string | null
  /** Why a goods receipt was cancelled (ERPCO-713). */
  cancelReason?: string | null
  /** Who the document names; a document posted before has none (ERPCO-548). */
  employeeId?: string | null
  employeeName?: string | null
}

/** A transfer sent and then received (decision 55): `open` while something is on the way. Other documents have none. */
export type TransitState = 'open' | 'closed'

export type StockDocumentRow = StockDocumentHeader & {
  lineCount: number
  hasZeroCost?: boolean
  /** A goods receipt only; null when none was named. */
  supplierName?: string | null
  /** A goods receipt only: the value it brought into stock, left out for a user who may not see costs. */
  totalCost?: { amount: string; currency: string }
  transitState?: TransitState
  /** A receipt was recorded, and one of its quantities differed from what was sent. */
  received?: boolean
  differed?: boolean
  /** What is still on the way, per sent line; `goingBack` is the part the receiving side sent back. */
  open?: { productId: string; quantity: string; goingBack: string }[]
}

/** One action on a transfer whose goods were on the way, with what it did to each quantity. */
export type TransferReceipt = {
  id: string
  kind: 'received' | 'returned' | 'written_off'
  date: string
  recordedAt: string
  employeeName: string
  note?: string | null
  lines: {
    lineNo?: number | null
    productId: string
    outcome: string
    quantity: string
    cost?: { amount: string; currency: string } | null
    reason?: string | null
    note?: string | null
  }[]
}

/** The costs are left out when the server does not show them to this user; the screen then has no cost columns. */
export type StockDocumentLine = {
  lineNo: number
  productId: string
  quantity: string
  unitCost?: string | null
  totalCost?: { amount: string; currency: string } | null
  characteristicId?: string | null
  /** A transfer on the way only: what is not closed yet, and the part of it going back. */
  open?: string
  goingBack?: string
}

export type StockDocument = StockDocumentHeader & {
  transitState?: TransitState
  receipts?: TransferReceipt[]
  /** The order a transfer was sent for. */
  salesOrder?: { id: string; number: string | null }
  /** A receipt's supplier, by name only, and the number on the supplier's paper. */
  supplierName?: string | null
  supplierDocumentNumber?: string | null
  lines: StockDocumentLine[]
  /** The movements that took a cancelled opening document back, with negative figures. */
  reversalLines?: StockDocumentLine[]
}

export async function listStockDocuments(
  kind: DocumentKind,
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

export type WarehouseInput = { code: string; name: string; isActive: boolean; kind: WarehouseKind }

/** A null id creates; otherwise the warehouse is updated (it is deactivated, never deleted). */
export async function saveWarehouse(id: string | null, input: WarehouseInput): Promise<Warehouse> {
  return readJson<Warehouse>(
    await apiFetch(
      id ? `/api/inventory/warehouses/${id}` : '/api/inventory/warehouses',
      jsonRequest(input, id ? 'PUT' : 'POST'),
    ),
  )
}

/** A state goods can be in (plan 58). `isNew` marks the built-in "New", which the company cannot change. */
export type StockState = { id: string; name: string; canBeSold: boolean; isActive: boolean; isNew: boolean }

export type StockStateInput = { name: string; canBeSold: boolean; isActive: boolean }

export async function listStockStates(signal?: AbortSignal): Promise<StockState[]> {
  return readJson<StockState[]>(await apiFetch('/api/inventory/states', { signal }))
}

/** Writing a state needs `inventory.settings.manage`. A state is deactivated, never deleted. */
export async function saveStockState(id: string | null, input: StockStateInput): Promise<StockState> {
  const url = id ? `/api/inventory/states/${id}` : '/api/inventory/states'
  return readJson<StockState>(await apiFetch(url, jsonRequest(input, id ? 'PUT' : 'POST')))
}
