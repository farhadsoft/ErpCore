import { apiFetch } from '../auth/apiFetch'
import { failure } from './api'
import type { PaymentMethod } from './payments'

/* Money taken in advance on a customer order (`/api/payments/orders/{id}/advances`). Every amount is the server's own. */

export interface AdvanceRow {
  id: string
  kind: 'received' | 'refund'
  date: string
  method: PaymentMethod
  /** A decimal string: positive when the row raised what is held. */
  amount: string
  currency: string
  /** The row this one undoes. */
  reversesId: string | null
  /** The row that undid this one. */
  reversedById: string | null
}

export interface OrderAdvances {
  currency: string
  /** What was taken less what was given back or used on invoices. */
  held: string
  /** How much more the order's open goods allow. */
  canTake: string
  /** Newest first. */
  rows: AdvanceRow[]
}

export interface AdvanceInput {
  method: PaymentMethod
  /** A decimal string with a dot, never a JSON number. */
  amount: string
  /** The till of cash or card money; without it the server takes the order's shop. */
  warehouseId?: string
}

const orderAdvances = (orderId: string) => `/api/payments/orders/${encodeURIComponent(orderId)}/advances`

export async function getAdvances(orderId: string, signal?: AbortSignal): Promise<OrderAdvances> {
  const response = await apiFetch(orderAdvances(orderId), { signal })
  if (!response.ok) throw await failure(response)
  return (await response.json()) as OrderAdvances
}

/** The server takes every write of this money only with a key, so a lost answer can be asked again. No write names a date: it is today's. */
async function send(path: string, body: unknown, idempotencyKey: string): Promise<void> {
  const response = await apiFetch(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'Idempotency-Key': idempotencyKey },
    body: JSON.stringify(body),
  })
  if (!response.ok) throw await failure(response)
}

export const takeAdvance = (orderId: string, input: AdvanceInput, key: string) => send(orderAdvances(orderId), input, key)

export const giveBackAdvance = (orderId: string, input: AdvanceInput & { reason: string }, key: string) =>
  send(`${orderAdvances(orderId)}/refunds`, input, key)

export const reverseAdvance = (id: string, input: { reason: string }, key: string) =>
  send(`/api/payments/advances/${encodeURIComponent(id)}/reverse`, input, key)
