import { apiFetch } from '../auth/apiFetch'
import { failure, type InvoiceDetail } from './api'
import type { OrderTransfer, SendRow } from './orderSend'

/* Customer orders (`/api/sales/orders`). An order holds what was asked for; its amounts are priced by the preview, never here. */

export interface OrderLine {
  id: string
  lineNo: number
  productId: string
  quantity: string
  unitPrice: string
  discountPercent: string
  /** Read from the catalog when the order is answered; the order list leaves them out. */
  productName?: string | null
  unitCode?: string | null
  /** What no invoice has taken yet, counted over every shop's invoices. */
  openQuantity?: string | null
  characteristicId?: string | null
  characteristic?: string | null
  /** Today's price, only where money was taken on the order and it is lower than the line's after its discount. */
  todayPrice?: string | null
}

/** How far an order is paid, moved or sold, as the server counts it from the order's documents. */
export type OrderState = 'none' | 'part' | 'full'

/**
 * The list and the read of one order carry these; the answer to a save carries none. `moved` is left out where the question does
 * not arise (an order without goods, or one sold in full that nothing was sent for), `paid` without `payments.read`.
 */
export interface OrderStates {
  sold?: OrderState
  moved?: OrderState
  paid?: { state: OrderState; amount: string; total: string }
}

/** One invoice made from the order; a member of some shops is shown only those shops' invoices. */
export interface OrderInvoice {
  id: string
  /** A draft has none. */
  number?: string | null
  status: 'draft' | 'posted'
  issueDate: string
  warehouseId: string
  markedForDeletion: boolean
}

export interface OrderDetail extends OrderStates {
  id: string
  /** Given at the order's first save; it never changes. */
  number?: string | null
  customerId: string
  customerName: string | null
  orderDate: string
  /** Where the goods are reserved; an order may name none. */
  warehouseId?: string | null
  comment?: string | null
  /** The user who created it; old documents name none. */
  createdBy?: string | null
  status: 'draft' | 'invoiced'
  /** The first invoice made from the order that is not marked for deletion, once there is one. */
  invoiceId: string | null
  invoices?: OrderInvoice[]
  /** The transfers made for the order, oldest first. */
  transfers?: OrderTransfer[]
  /** Its goods per product and series, and what has gone to the shop. */
  toSend?: SendRow[]
  markedForDeletion: boolean
  lines: OrderLine[]
  version: number
  priceListId?: string | null
  priceListName?: string | null
}

export interface OrderInput {
  customerId: string
  orderDate: string
  /** A save replaces the order: leaving it out takes the warehouse off. */
  warehouseId?: string
  /** Like the warehouse: a save that leaves it out clears it. */
  comment?: string
  lines: { productId: string; quantity: string; unitPrice: string; discountPercent: string; characteristicId?: string }[]
  version?: number
  priceListId?: string
}

const path = (id: string) => `/api/sales/orders/${encodeURIComponent(id)}`

async function answer<T>(response: Response): Promise<T> {
  if (!response.ok) throw await failure(response)
  return (await response.json()) as T
}

const send = (url: string, method: 'POST' | 'PUT', body?: unknown, idempotencyKey?: string) =>
  apiFetch(url, {
    method,
    headers: {
      ...(body === undefined ? {} : { 'Content-Type': 'application/json' }),
      ...(idempotencyKey ? { 'Idempotency-Key': idempotencyKey } : {}),
    },
    body: body === undefined ? undefined : JSON.stringify(body),
  })

export async function getOrder(id: string, signal?: AbortSignal): Promise<OrderDetail> {
  return answer(await apiFetch(path(id), { signal }))
}

/** A line sold at an order's older price, below the lowest price (decision 85). */
export interface OldPriceSale {
  id: string
  date: string
  orderId: string
  orderNumber: string
  invoiceId: string
  invoiceNumber: string | null
  warehouseId: string
  productName: string
  unitCode: string
  quantity: string
  unitPrice: string
  discountPercent: string
  /** Null where the product had no lowest price. */
  lowestPrice: string | null
  /** The money taken for the order when it was sold; only for `payments.read`. */
  deposit: string | null
  currency: string
  createdBy: string | null
  postedBy: string
}

/** The latest first; `cursor` is the last id of the page before. */
export async function listOldPriceSales(
  filter: { from: string | null; to: string | null; warehouseId?: string; limit: number; cursor: string | null },
  signal?: AbortSignal,
): Promise<OldPriceSale[]> {
  const query = new URLSearchParams({ limit: String(filter.limit) })
  if (filter.from) query.set('from', filter.from)
  if (filter.to) query.set('to', filter.to)
  if (filter.warehouseId) query.set('warehouseId', filter.warehouseId)
  if (filter.cursor) query.set('cursor', filter.cursor)
  return answer(await apiFetch(`/api/sales/old-price-sales?${query}`, { signal }))
}

export async function createOrder(input: OrderInput, idempotencyKey: string): Promise<OrderDetail> {
  return answer(await send('/api/sales/orders', 'POST', input, idempotencyKey))
}

export async function updateOrder(id: string, input: OrderInput): Promise<OrderDetail> {
  return answer(await send(path(id), 'PUT', input))
}

export async function markOrder(id: string, marked: boolean): Promise<void> {
  await answer(await send(`${path(id)}/${marked ? 'mark' : 'unmark'}-for-deletion`, 'POST'))
}

/** One order line and how much of it this invoice takes. */
export interface SellLine {
  orderLineId: string
  quantity: string
  /** Without it the order line's own series is sold. */
  characteristicId?: string
  /** Sells at the line's `todayPrice` without a discount; the server finds the price. */
  useTodayPrice?: boolean
}

/**
 * Makes an invoice draft of the named lines (without `lines`, of everything still open). The `Idempotency-Key` replays the answer,
 * so a lost one is recovered by sending the same body again.
 */
export async function invoiceOrder(
  id: string,
  body: { issueDate: string; warehouseId: string; version: number; lines?: SellLine[] },
  idempotencyKey: string,
): Promise<InvoiceDetail> {
  return answer(await send(`${path(id)}/invoice`, 'POST', body, idempotencyKey))
}
