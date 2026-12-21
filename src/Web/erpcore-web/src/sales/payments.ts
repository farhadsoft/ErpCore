import { apiFetch } from '../auth/apiFetch'
import { failure } from './api'

/* A payment receipt against one posted invoice, and what that invoice is still owed (`/api/payments`). */

export interface Receivable {
  outstanding: string
  currency: string
  /** The invoice's gross, its credit notes and its payments: outstanding is gross − credited − paid. */
  gross?: string
  credited?: string
  paid?: string
}

export interface PaymentInput {
  invoiceId: string
  paymentDate: string
  method: 'cash' | 'bank'
  /** A decimal string with a dot, never a JSON number. */
  amount: string
}

export async function getReceivable(invoiceId: string, signal?: AbortSignal): Promise<Receivable> {
  const response = await apiFetch(`/api/payments/receivables/${encodeURIComponent(invoiceId)}`, { signal })
  if (!response.ok) throw await failure(response)
  return (await response.json()) as Receivable
}

export async function createPayment(input: PaymentInput, idempotencyKey: string): Promise<void> {
  const response = await apiFetch('/api/payments/payments', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'Idempotency-Key': idempotencyKey },
    body: JSON.stringify(input),
  })
  if (!response.ok) throw await failure(response)
}
