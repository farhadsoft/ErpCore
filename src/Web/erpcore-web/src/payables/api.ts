import { apiFetch } from '../auth/apiFetch'
import { getJson, PAGE_SIZE, withQuery } from '../journal/api'
import type { PeriodRange } from '../journal/period'
import type { JournalPage } from '../journal/useJournal'
import { readProblem } from '../metadata/api'

/* What the company owes its suppliers and what it pays them (`/api/payments`). Every amount is a decimal string. */

/** One supplier; without one, the goods received from nobody named, which cannot be paid. */
export type PayableRow = {
  supplierId: string | null
  supplierName: string | null
  /** The goods receipts not fully paid: an opening debt is not one. */
  receipts: number
  /** The date of the oldest open debt. */
  since: string | null
  owed: string
}

export type Payables = { total: string; suppliers: number; rows: PayableRow[]; currency: string }

export type OpenDebt = {
  kind: 'opening' | 'receipt'
  id: string
  number: string | null
  date: string
  warehouseName: string | null
  amount: string
  paid: string
  owed: string
}

/** One supplier's account: the open debts in the order a payment closes them. */
export type Payable = {
  supplierId: string
  supplierName: string
  owed: string
  since: string | null
  debts: OpenDebt[]
  currency: string
}

export type SupplierPayment = {
  id: string
  number: string
  date: string
  supplierId: string
  supplierName: string
  method: 'cash' | 'bank'
  warehouseId: string | null
  warehouseName: string | null
  /** A reversal carries a minus. */
  amount: string
  currency: string
  comment: string | null
  reversesId: string | null
  reversedById: string | null
  reason: string | null
  books: 'posted' | 'pending' | 'failed'
}

/** `owed` is the debt the user was shown: the server refuses the payment when it is another one by now. */
export type SupplierPaymentInput = {
  supplierId: string
  date: string
  method: 'cash' | 'bank'
  amount: string
  owed: string
  warehouseId?: string
}

export type SupplierDebt = {
  id: string
  supplierId: string
  supplierName: string
  entryDate: string
  amount: string
  currency: string
  books: 'posted' | 'pending' | 'failed'
}

/** As the list sends it: `paid` is what the payments to the supplier have closed of this debt, `remaining` the rest of it. */
export type ListedSupplierDebt = SupplierDebt & { paid: string; remaining: string }

async function post<T>(url: string, body: unknown, idempotencyKey: string): Promise<T> {
  const response = await apiFetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'Idempotency-Key': idempotencyKey },
    body: JSON.stringify(body),
  })
  if (!response.ok) throw await readProblem(response)
  return (await response.json()) as T
}

const path = (id: string) => encodeURIComponent(id)

export const listPayables = (signal: AbortSignal) => getJson<Payables>('/api/payments/payables', signal)

export const readPayable = (supplierId: string, signal: AbortSignal) =>
  getJson<Payable>(`/api/payments/payables/${path(supplierId)}`, signal)

export const paySupplier = (input: SupplierPaymentInput, idempotencyKey: string) =>
  post<SupplierPayment>('/api/payments/supplier-payments', input, idempotencyKey)

/** One page of the list, newest first; the start of the next page comes in the `Next-Cursor` header. */
export async function listSupplierPaymentPage(
  range: PeriodRange,
  cursor: string | null,
  signal: AbortSignal,
  method: SupplierPayment['method'] | '' = '',
): Promise<JournalPage<SupplierPayment>> {
  const query = { from: range.from, to: range.to, method, limit: PAGE_SIZE, cursor }
  const response = await apiFetch(withQuery('/api/payments/supplier-payments', query), { signal })
  if (!response.ok) throw await readProblem(response)
  const { rows } = (await response.json()) as { rows: SupplierPayment[] }
  return { rows, next: response.headers.get('Next-Cursor') }
}

export const reverseSupplierPayment = (id: string, input: { date: string; reason: string }, idempotencyKey: string) =>
  post<SupplierPayment>(`/api/payments/supplier-payments/${path(id)}/reverse`, input, idempotencyKey)

export const listSupplierDebts = async (signal: AbortSignal) =>
  (await getJson<{ rows: ListedSupplierDebt[] }>('/api/payments/supplier-opening-debts', signal)).rows

/** All the lines are saved or none. */
export const recordSupplierDebts = (lines: { supplierId: string; amount: string }[], idempotencyKey: string) =>
  post<{ rows: SupplierDebt[] }>('/api/payments/supplier-opening-debts', { lines }, idempotencyKey)

/** The reversal is dated as the debt, so no date is sent. */
export const reverseSupplierDebt = (id: string, reason: string, idempotencyKey: string) =>
  post<SupplierDebt>(`/api/payments/supplier-opening-debts/${path(id)}/reverse`, { reason }, idempotencyKey)
