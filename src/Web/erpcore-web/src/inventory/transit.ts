import { apiFetch } from '../auth/apiFetch'
import { getJson, withQuery } from '../journal/api'
import type { MessageKey } from '../i18n/locale'
import { addDecimals } from '../journal/decimal'
import { jsonRequest, readJson } from '../metadata/api'
import { withTimeout, type StockDocument, type StockDocumentRow } from './api'

/** Transfers sent and then received (decisions 55, 57): what is on the way, and receiving it. */

/** The difference of two decimal strings, exact. */
export const minus = (a: string, b: string): string => addDecimals([a, b.startsWith('-') ? b.slice(1) : `-${b}`]) ?? '0'

export const sum = (values: readonly string[]): string => addDecimals(values) ?? '0'

export const isPositive = (value: string): boolean => !value.startsWith('-') && /[1-9]/.test(value)

/** What the receiving side can still take of a line: what is open and not going back. */
export const expectedOf = (line: StockDocument['lines'][number]) => minus(line.open ?? '0', line.goingBack ?? '0')

export const REASONS: Record<string, MessageKey> = {
  short: 'transit.reason.short',
  damaged: 'transit.reason.damaged',
  wrong_goods: 'transit.reason.wrongGoods',
  extra: 'transit.reason.extra',
}

export type TransitMarkKind = 'way' | 'difference' | 'back' | 'received' | 'closed'

/**
 * The marks of a transfer. While it is open: goods going back, and what else is still expected, which reads as a difference
 * once something was received. Closed: whether anything differed. One moved in one step was received when it was posted.
 */
function marksOf(
  state: 'open' | 'closed' | undefined,
  received: boolean,
  differed: boolean,
  open: readonly { quantity: string; goingBack: string }[],
): TransitMarkKind[] {
  if (state !== 'open') return [differed ? 'closed' : 'received']
  const expected = open.some((line) => isPositive(minus(line.quantity, line.goingBack)))
  const back = open.some((line) => isPositive(line.goingBack))
  return [...(expected ? [received ? ('difference' as const) : ('way' as const)] : []), ...(back ? ['back' as const] : [])]
}

export const rowMarks = (row: StockDocumentRow) =>
  marksOf(row.transitState, row.received === true, row.differed === true, row.open ?? [])

/** The outcomes that are no difference: all of it arrived, a damaged item taken in, or more than was sent noted. */
const AS_SENT = new Set(['good', 'damaged_in', 'extra'])

export const documentMarks = (document: StockDocument) =>
  marksOf(
    document.transitState,
    (document.receipts ?? []).some((receipt) => receipt.kind === 'received'),
    (document.receipts ?? []).some((receipt) => receipt.lines.some((line) => !AS_SENT.has(line.outcome))),
    document.lines.map((line) => ({ quantity: line.open ?? '0', goingBack: line.goingBack ?? '0' })),
  )

/** The transfers with something on the way that the member may see, newest first. */
export async function listOnTheWay(warehouseId: string, signal: AbortSignal): Promise<StockDocumentRow[]> {
  const page = await getJson<{ items: StockDocumentRow[] }>(
    withQuery('/api/inventory/documents', { onTheWay: 'true', limit: ON_THE_WAY_LIMIT, warehouseId }),
    signal,
  )
  return page.items ?? []
}

/** As many as one page of the list holds; a company with more sees the newest and a `+` beside the number. */
export const ON_THE_WAY_LIMIT = 200

export type ReceiptLineInput = {
  lineNo: number
  good: string
  damagedIn?: string
  damagedBack?: string
  extra?: string
  reason?: 'short' | 'wrong_goods'
  note?: string
}

/** One action on a transfer. The same key on a retry records it once. */
async function act(id: string, action: string, body: object, idempotencyKey: string): Promise<StockDocument> {
  const request = jsonRequest(body, 'POST')
  return withTimeout(async (signal) =>
    readJson<StockDocument>(
      await apiFetch(`/api/inventory/documents/${id}/${action}`, {
        ...request,
        headers: { ...request.headers, 'Idempotency-Key': idempotencyKey },
        signal,
      }),
    ),
  )
}

/** What arrived, one entry for every sent line. */
export const receiveTransfer = (id: string, lines: ReceiptLineInput[], key: string) => act(id, 'receipts', { lines }, key)

export type ReturnLineInput = { lineNo: number; quantity: string }

/** Goods the receiving side sent back are in the sending warehouse again. */
export const confirmReturn = (id: string, lines: ReturnLineInput[], note: string, key: string) =>
  act(id, 'return-confirmations', { lines, ...(note && { note }) }, key)

/** Goods that never arrived, or never left, go back into the sending warehouse. */
export const returnUnarrived = (id: string, lines: ReturnLineInput[], key: string) => act(id, 'returns', { lines }, key)

export type WriteOffLineInput = { lineNo: number; neverArrived?: string; goingBack?: string }

/** Goods on the way are booked as lost. */
export const writeOffTransfer = (id: string, lines: WriteOffLineInput[], key: string) => act(id, 'write-offs', { lines }, key)

export type OpenTransfer = {
  documentId: string
  number: string | null
  /** Coming to the warehouse asked about, or sent from it. */
  direction: 'to_warehouse' | 'from_warehouse'
  otherWarehouseId: string
  productId: string
  quantity: string
  goingBack: string
}

/** The most products the server takes by name in one question; a count can hold more. */
const NAMED_PRODUCTS_LIMIT = 100

/** The goods on the way to and from a warehouse, of these products. */
export async function getOpenTransfers(warehouseId: string, productIds: string[], outer: AbortSignal): Promise<OpenTransfer[]> {
  // Above the limit nothing is named: the server then lists all, and the rows of these products are kept.
  const named = productIds.length > NAMED_PRODUCTS_LIMIT ? [] : productIds
  const url = withRepeated(`/api/inventory/warehouses/${warehouseId}/open-transfers`, 'productId', named)
  // A server that stays silent must not keep the question before posting waiting for ever.
  const rows = await withTimeout((signal) => getJson<OpenTransfer[]>(url, signal), outer)
  const wanted = new Set(productIds)
  return rows.filter((row) => wanted.has(row.productId))
}

const withRepeated = (path: string, name: string, values: string[]) =>
  values.length === 0 ? path : `${path}?${values.map((value) => `${name}=${encodeURIComponent(value)}`).join('&')}`

const CHANGED = 'erpcore:transit-changed'

/** Says that what is on the way may have changed, so the menu's number is read again. */
export const transitChanged = () => window.dispatchEvent(new Event(CHANGED))

export function onTransitChange(listener: () => void): () => void {
  window.addEventListener(CHANGED, listener)
  return () => window.removeEventListener(CHANGED, listener)
}
