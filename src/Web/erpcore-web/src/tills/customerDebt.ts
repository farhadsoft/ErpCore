/* One customer's debt in one sum, and a payment of it (`/api/payments/customers`, ERPCO-802). Every amount is a decimal string. */
import { apiFetch } from '../auth/apiFetch'
import { isAbove } from '../documents/money'
import { getJson, type Payment } from '../journal/api'
import { addDecimals } from '../journal/decimal'
import { readProblem } from '../metadata/api'
import type { PaymentMethod } from '../sales/payments'
import { opposite } from './TillAfter'

/** One document that still owes: an invoice, or a debt from before ErpCore. */
export type CustomerDebtRow = { kind: 'invoice' | 'opening_debt'; id: string; number: string; date: string; remaining: string }

export type CustomerDebt = {
  customerId: string
  customerName: string
  currency: string
  /** Everything left to pay: every shop's invoices and the debts from before ErpCore. */
  total: string
  /** What this member may take; `rows` is what it is made of, oldest first. */
  here: string
  /** A shop's retail buyer pays each invoice from the invoice. */
  retailBuyer: boolean
  rows: CustomerDebtRow[]
  /** What is left of the advances from before ErpCore, never taken off `total`; null for a member limited to some shops. */
  oldAdvance: string | null
}

export type CustomerPaymentInput = { method: PaymentMethod; amount: string; warehouseId?: string }

export type CustomerPayment = {
  paymentDate: string
  method: PaymentMethod
  amount: string
  currency: string
  warehouseId: string | null
  /** One payment for each document the money paid. */
  rows: (PaidDocument & { id: string })[]
}

/** A document a take paid, and how much of it. */
export type PaidDocument = { kind: CustomerDebtRow['kind']; documentId: string; number: string; amount: string }

/** The take a payment belongs to, as its receipt says it. */
export type PaymentTake = {
  customerName: string | null
  /** The sum of `documents`. */
  amount: string
  /** What the customer has left to pay in all; null for the retail buyer of a shop. */
  stillOwed: string | null
  /** Empty for the retail buyer of a shop, and for a member who may not see every document of the take. */
  documents: (PaidDocument & { paymentId: string })[]
}

export const readPaymentTake = (paymentId: string, signal?: AbortSignal) =>
  getJson<PaymentTake>(`/api/payments/payments/${encodeURIComponent(paymentId)}/take`, signal)

export const readCustomerDebt = (customerId: string, signal?: AbortSignal) =>
  getJson<CustomerDebt>(`/api/payments/customers/${encodeURIComponent(customerId)}/debt`, signal)

export async function payCustomerDebt(
  customerId: string,
  input: CustomerPaymentInput,
  idempotencyKey: string,
): Promise<CustomerPayment> {
  const response = await apiFetch(`/api/payments/customers/${encodeURIComponent(customerId)}/payment`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'Idempotency-Key': idempotencyKey },
    body: JSON.stringify(input),
  })
  if (!response.ok) throw await readProblem(response)
  return (await response.json()) as CustomerPayment
}

/** What an amount pays of each row, oldest first, as the server splits it; null for a row it does not reach. */
export function spread(rows: readonly CustomerDebtRow[], amount: string): (string | null)[] {
  let left = amount
  return rows.map((row) => {
    if (!isAbove(left, '0')) return null
    const taken = isAbove(left, row.remaining) ? row.remaining : left
    left = addDecimals([left, opposite(taken)]) ?? '0'
    return taken
  })
}

/** The first payment a take wrote. Its receipt is of the whole take, which the server tells by any of its payments. */
export function firstPayment({ rows: [row], ...taken }: CustomerPayment): Payment {
  const invoice = row.kind === 'invoice'
  return {
    ...taken,
    id: row.id,
    amount: row.amount,
    invoiceId: invoice ? row.documentId : null,
    openingDebtId: invoice ? null : row.documentId,
  } as Payment
}
