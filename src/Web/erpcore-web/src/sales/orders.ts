import { apiFetch } from '../auth/apiFetch'
import { failure, type InvoiceDetail } from './api'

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
}

export interface OrderDetail {
  id: string
  customerId: string
  customerName: string | null
  orderDate: string
  /** Where the goods are reserved; an order may name none. */
  warehouseId?: string | null
  comment?: string | null
  /** The user who created it; old documents name none. */
  createdBy?: string | null
  status: 'draft' | 'invoiced'
  /** The invoice made from the order, once there is one. */
  invoiceId: string | null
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
  lines: { productId: string; quantity: string; unitPrice: string; discountPercent: string }[]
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

export async function createOrder(input: OrderInput, idempotencyKey: string): Promise<OrderDetail> {
  return answer(await send('/api/sales/orders', 'POST', input, idempotencyKey))
}

export async function updateOrder(id: string, input: OrderInput): Promise<OrderDetail> {
  return answer(await send(path(id), 'PUT', input))
}

export async function markOrder(id: string, marked: boolean): Promise<void> {
  await answer(await send(`${path(id)}/${marked ? 'mark' : 'unmark'}-for-deletion`, 'POST'))
}

/**
 * Makes the order's invoice draft. The server does not read an `Idempotency-Key` here; a second call is refused with
 * `sales.order_already_invoiced`, so a lost answer is recovered by reading the order's `invoiceId`.
 */
export async function invoiceOrder(
  id: string,
  body: { issueDate: string; warehouseId: string },
  idempotencyKey: string,
): Promise<InvoiceDetail> {
  return answer(await send(`${path(id)}/invoice`, 'POST', body, idempotencyKey))
}
