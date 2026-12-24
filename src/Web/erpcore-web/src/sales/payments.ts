import { apiFetch } from '../auth/apiFetch'
import type { Payment } from '../journal/api'
import { failure } from './api'

/* A payment receipt against one posted invoice, and what that invoice is still owed (`/api/payments`). */

export type PaymentMethod = 'cash' | 'card' | 'bank'

export interface Receivable {
  outstanding: string
  currency: string
  /** The invoice's gross, its credit notes and what was paid less what was given back: outstanding is gross − credited − paid. */
  gross?: string
  credited?: string
  paid?: string
  /** The most that can still be given back to the buyer. */
  refundable?: string
  /** The latest date among the invoice's payments and credit notes, `yyyy-MM-dd`. */
  latestDocumentDate?: string | null
}

export interface PaymentInput {
  invoiceId: string
  paymentDate: string
  method: PaymentMethod
  /** A decimal string with a dot, never a JSON number. */
  amount: string
  /** The till of cash or card money; without it the server takes the invoice's shop. */
  warehouseId?: string
}

export async function getReceivable(invoiceId: string, signal?: AbortSignal): Promise<Receivable> {
  const response = await apiFetch(`/api/payments/receivables/${encodeURIComponent(invoiceId)}`, { signal })
  if (!response.ok) throw await failure(response)
  return (await response.json()) as Receivable
}

/** Takes a payment or a refund recorded by mistake back: the server adds the opposite row and answers it. */
export async function reverseEntry(
  entry: { id: string; kind?: 'payment' | 'refund' },
  input: { date: string; reason: string },
  idempotencyKey: string,
): Promise<Payment> {
  const list = entry.kind === 'refund' ? 'refunds' : 'payments'
  const response = await apiFetch(`/api/payments/${list}/${encodeURIComponent(entry.id)}/reverse`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'Idempotency-Key': idempotencyKey },
    body: JSON.stringify(input),
  })
  if (!response.ok) throw await failure(response)
  return (await response.json()) as Payment
}

export interface RefundInput {
  invoiceId: string
  method: PaymentMethod
  /** A decimal string with a dot, never a JSON number. */
  amount: string
  /** Card and bank only: the server dates cash itself and refuses a date that was sent. */
  refundDate?: string
  /** The till of cash or card money; without it the server takes the invoice's shop. */
  warehouseId?: string
}

/** Money given back to the buyer. The server takes it only with a key, so a lost answer can be asked again. */
export async function createRefund(input: RefundInput, idempotencyKey: string): Promise<void> {
  const response = await apiFetch('/api/payments/refunds', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'Idempotency-Key': idempotencyKey },
    body: JSON.stringify(input),
  })
  if (!response.ok) throw await failure(response)
}

export async function createPayment(input: PaymentInput, idempotencyKey: string): Promise<void> {
  const response = await apiFetch('/api/payments/payments', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'Idempotency-Key': idempotencyKey },
    body: JSON.stringify(input),
  })
  if (!response.ok) throw await failure(response)
}
