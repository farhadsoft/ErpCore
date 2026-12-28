import { apiFetch } from '../auth/apiFetch'
import { getJson, withQuery } from '../journal/api'
import { addDecimals } from '../journal/decimal'
import { failure } from './api'

/* Sending the goods of a customer order to its shop. Nothing here reads a price, a customer or any money. */

/** One product (and series) of an order's goods, and how much of it has gone to the shop. */
export interface SendRow {
  productId: string
  productName: string | null
  characteristicId?: string | null
  characteristic?: string | null
  quantity: string
  /** Taken in by the shop. */
  moved: string
  inTransit: string
  leftToSend: string
}

/** A transfer made for an order. */
export interface OrderTransfer {
  documentId: string
  number?: string | null
  documentDate: string
  /** Some of its goods are in no warehouse yet. */
  onTheWay?: boolean
}

/** An order as the warehouse sees it. */
export interface TransferableOrder {
  id: string
  number?: string | null
  warehouseId: string
  orderDate: string
  lines: SendRow[]
}

export type SendLine = { productId: string; quantity: string; characteristicId?: string }

/** The most orders the server answers at once. */
const PAGE = 200

export const rowKey = (row: { productId: string; characteristicId?: string | null }) =>
  `${row.productId}:${row.characteristicId ?? ''}`

export const isPositive = (value: string) => !value.startsWith('-') && /[1-9]/.test(value)

const minus = (a: string, b: string) => addDecimals([a, b.startsWith('-') ? b.slice(1) : `-${b}`]) ?? '0'

/**
 * All orders with goods left to send, newest first. The server's list takes no filter, so every page is read and the screen
 * filters what it holds.
 */
export async function listTransferable(signal?: AbortSignal): Promise<TransferableOrder[]> {
  const stop = signal ?? new AbortController().signal
  const found: TransferableOrder[] = []
  let cursor: string | null = null
  for (;;) {
    const page: TransferableOrder[] = await getJson<TransferableOrder[]>(
      withQuery('/api/sales/orders/transferable', { limit: PAGE, cursor }),
      stop,
    )
    found.push(...page)
    if (page.length < PAGE) return found
    cursor = page[page.length - 1].id
  }
}

export async function sendForOrder(
  orderId: string,
  body: { fromWarehouseId: string; lines: SendLine[] },
  idempotencyKey: string,
): Promise<{ documentId: string; number: string | null }> {
  const response = await apiFetch(`/api/sales/orders/${encodeURIComponent(orderId)}/transfer`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'Idempotency-Key': idempotencyKey },
    body: JSON.stringify(body),
  })
  if (!response.ok) throw await failure(response)
  return (await response.json()) as { documentId: string; number: string | null }
}

type StockRow = {
  productId: string
  quantity: string
  /** Set when some of the quantity is of a series or in a state other than New. */
  parts?: { characteristicId?: string | null; stateId?: string | null; quantity: string }[]
}

/** The stock of these products in one of the member's own warehouses; 100 products a request. */
export async function sourceStock(
  warehouseId: string,
  productIds: readonly string[],
  signal: AbortSignal,
): Promise<ReadonlyMap<string, StockRow>> {
  const found = new Map<string, StockRow>()
  for (let at = 0; at < productIds.length; at += 100) {
    const query = new URLSearchParams(productIds.slice(at, at + 100).map((id) => ['productId', id]))
    query.set('warehouseId', warehouseId)
    for (const row of await getJson<StockRow[]>(`/api/inventory/stock?${query.toString()}`, signal)) found.set(row.productId, row)
  }
  return found
}

/**
 * How much of a product, New and of this series (none: without a series), the warehouse holds. A row without parts is all New and
 * without a series.
 */
export function inStock(row: StockRow | undefined, characteristicId: string): string {
  if (!row) return '0'
  if (!row.parts) return characteristicId ? '0' : row.quantity
  return (
    addDecimals(
      row.parts
        .filter((part) => !part.stateId && (part.characteristicId ?? '') === characteristicId)
        .map((part) => part.quantity),
    ) ?? '0'
  )
}

/**
 * The moved and on-the-way figures of each order line. The server counts them per product and series, so lines alike are filled
 * in table order, each up to its quantity; the last of them takes what is over.
 */
export function movedByLine(
  lines: readonly { productId: string; characteristicId?: string | null; quantity: string }[],
  rows: readonly SendRow[],
): ({ moved: string; inTransit: string } | null)[] {
  const left = new Map(rows.map((row) => [rowKey(row), { moved: row.moved, inTransit: row.inTransit }]))
  const last = new Map(lines.map((line, index) => [rowKey(line), index]))
  return lines.map((line, index) => {
    const rest = left.get(rowKey(line))
    if (!rest) return null
    const all = last.get(rowKey(line)) === index
    let room = line.quantity
    const take = (from: string) => {
      const taken = all || !isPositive(minus(from, room)) ? from : room
      room = minus(room, taken)
      return taken
    }
    const moved = take(rest.moved)
    const inTransit = take(rest.inTransit)
    rest.moved = minus(rest.moved, moved)
    rest.inTransit = minus(rest.inTransit, inTransit)
    return { moved, inTransit }
  })
}
