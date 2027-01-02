import { apiFetch } from '../auth/apiFetch'
import type { MessageKey } from '../i18n/locale'
import { readProblem } from '../metadata/api'
import type { JournalPage } from './useJournal'
import type { PeriodRange } from './period'
import type { OrderStates } from '../sales/orders'

/**
 * The lists behind the journals that are not sales documents. Each function reads one existing endpoint as it is;
 * amounts and quantities stay the decimal strings the server sent.
 */

export const PAGE_SIZE = 50

export async function getJson<T>(url: string, signal?: AbortSignal): Promise<T> {
  const response = await apiFetch(url, { signal })
  if (!response.ok) {
    throw await readProblem(response)
  }

  return (await response.json()) as T
}

/** `path` with the parameters that have a value. */
export function withQuery(path: string, params: Record<string, string | number | null | undefined>): string {
  const query = new URLSearchParams()
  for (const [name, value] of Object.entries(params)) {
    if (value !== null && value !== undefined && value !== '') query.set(name, String(value))
  }

  const text = query.toString()
  return text ? `${path}?${text}` : path
}

export type SalesOrder = OrderStates & {
  id: string
  /** Given at the order's first save. */
  number?: string | null
  customerId: string
  orderDate: string
  status: 'draft' | 'invoiced'
  customerName: string | null
  markedForDeletion?: boolean
  comment?: string | null
  createdBy?: string | null
  lines: unknown[]
}

export async function listOrders(
  range: PeriodRange,
  filter: { q?: string; customerId?: string; status?: string },
  cursor: string | null,
  signal: AbortSignal,
): Promise<JournalPage<SalesOrder>> {
  const rows = await getJson<SalesOrder[]>(
    withQuery('/api/sales/orders', { limit: PAGE_SIZE, cursor, from: range.from, to: range.to, ...filter }),
    signal,
  )
  return { rows, next: rows.length === PAGE_SIZE ? rows[rows.length - 1].id : null }
}

/**
 * Money of an invoice, or (`advance…`) of a customer order: its rows name the order and no invoice. An undo has a kind of its own. A
 * server before 0.1.10 sent the kind of the row it takes back: ask `reversesId` what an undo is.
 */
export type PaymentKind =
  | 'payment'
  | 'refund'
  | 'payment_undo'
  | 'refund_undo'
  | 'advance'
  | 'advance_refund'
  | 'advance_undo'
  | 'advance_refund_undo'

/** The order a row of its money belongs to; empty on an invoice's row. */
export type OrderOfMoney = { orderId?: string | null; orderNumber?: string | null; customerId?: string | null }

/** The old debt a payment pays, or the old advance that was given back; empty on every other row. Such a row names no invoice. */
export type DebtOfMoney = { openingDebtId?: string | null; openingAdvanceId?: string | null; oldNumber?: string | null; customerName?: string | null }

export type Payment = OrderOfMoney & DebtOfMoney & {
  id: string
  invoiceId: string | null
  paymentDate: string
  method: 'cash' | 'card' | 'bank'
  /** Money given back carries a minus. */
  amount: string
  currency: string
  kind?: PaymentKind
  /** The user who recorded it. */
  createdBy?: string | null
  /** The moment it was recorded. */
  createdAt?: string
  /** The employee who took the money, where one is named. */
  employeeName?: string | null
  warehouseId?: string | null
  /** On an undo: the row it takes back. That row carries `reversedById`, the undo its `reason`. */
  reversesId?: string | null
  reversedById?: string | null
  reason?: string | null
}

/** One page of the list, newest first; the start of the next page comes in the `Next-Cursor` header. */
export async function listPaymentPage(
  range: PeriodRange,
  cursor: string | null,
  signal: AbortSignal,
  method: Payment['method'] | '' = '',
): Promise<JournalPage<Payment>> {
  const query = { from: range.from, to: range.to, method, limit: PAGE_SIZE, cursor }
  const response = await apiFetch(withQuery('/api/payments/payments', query), { signal })
  if (!response.ok) throw await readProblem(response)
  return { rows: (await response.json()) as Payment[], next: response.headers.get('Next-Cursor') }
}

/**
 * A money list added up by method over every row its filters ask for, not one page: one line for each method the list can
 * hold, also without rows. Money given back and undone is taken off.
 */
export type MethodTotals = {
  currency: string
  count: number
  total: string
  methods: { method: Payment['method']; count: number; amount: string }[]
}

/** Without a limit one answer carries every payment of the period: the day total reads its own day this way. */
export async function listPayments(range: PeriodRange, signal: AbortSignal): Promise<JournalPage<Payment>> {
  const rows = await getJson<Payment[]>(
    withQuery('/api/payments/payments', { from: range.from, to: range.to }),
    signal,
  )
  return { rows, next: null }
}

/** One method of a day. `in` and `back` are positive as recorded; `undone` carries the sign of what the undos add. */
export type MethodFigures = { in: string; back: string; undone: { count: number; amount: string }; result: string }

export type MoneyFigures = Record<Payment['method'], MethodFigures>

/** A row of a day's money. It has no reason and no "undone later" mark: the payment list has those. */
export type DayRow = OrderOfMoney & DebtOfMoney & {
  kind: PaymentKind
  id: string
  invoiceId: string | null
  warehouseId: string | null
  /** The business date. */
  date: string
  method: Payment['method']
  amount: string
  createdAt: string
  createdBy: string | null
  reversesId: string | null
}

/** An amount of one customer order. */
export type OrderAmount = { orderId: string; number: string | null; customerId: string; amount: string }

export type DayTotals = MoneyFigures & {
  date: string
  currency: string
  people: (MoneyFigures & { createdBy: string | null; warehouseId: string | null })[]
  rows: DayRow[]
  /** Entered during the day, dated another one; no total counts them. */
  otherDate: DayRow[]
  /** What invoices used of the orders' money and of the old advances that day, less what was taken back; no total counts it. */
  paidFromAdvances: { total: string; orders: OrderAmount[]; openingAdvances: HeldOpeningAdvance[] }
}

export type UnpaidRetail = {
  currency: string
  total: string
  invoices: { invoiceId: string; number: string; outstanding: string }[]
}

export const getUnpaidRetail = (warehouseId: string, signal: AbortSignal) =>
  getJson<UnpaidRetail>(withQuery('/api/payments/unpaid-retail', { warehouseId }), signal)

/** An empty `date` is the company's today; an empty `warehouseId` is every till. */
export const getDayTotals = (date: string, warehouseId: string, signal: AbortSignal) =>
  getJson<DayTotals>(withQuery('/api/payments/day-totals', { date, warehouseId }), signal)

/** What one shop sold on a date and is not paid for; a partly paid invoice stays with what is left (decision 183). */
export type SoldUnpaid = {
  date: string
  /** One sum of what is left per currency. */
  totals: { amount: string; currency: string }[]
  invoices: {
    invoiceId: string
    number: string
    customerId: string
    customerName: string
    amount: string
    outstanding: string
    currency: string
  }[]
}

/** An empty `date` is the company's today. */
export const getSoldUnpaid = (date: string, warehouseId: string, signal: AbortSignal) =>
  getJson<SoldUnpaid>(withQuery('/api/payments/day-totals/unpaid', { date, warehouseId }), signal)

/** An advance a customer had paid before the company started here: it belongs to no order. */
export type HeldOpeningAdvance = { id: string; number: string; customerId: string; amount: string }

/** The orders that hold money at the end of a date, and the old advances; `total` is of both. */
export type HeldMoney = { date: string; currency: string; total: string; orders: OrderAmount[]; openingAdvances: HeldOpeningAdvance[] }

/** An empty `date` is the company's today. */
export const getHeldMoney = (date: string, signal: AbortSignal) =>
  getJson<HeldMoney>(withQuery('/api/payments/advances/held', { date }), signal)

export type Movement = {
  id: string
  kind: 'receipt' | 'issue' | 'transfer' | 'count_adjustment' | 'opening' | 'opening_cancel' | 'receipt_cancel'
  /** What moved the goods; left out without a numbered document, or one this user may not read. */
  document?: { kind: 'receipt' | 'issue' | 'transfer' | 'opening' | 'count' | 'invoice' | 'credit_note'; id: string; number: string }
  warehouseId: string
  warehouseName: string | null
  productId: string
  quantity: string
  /** Both costs are left out when the server does not show them to this user; the screen then has no cost columns. */
  unitCost?: string
  totalCost?: { amount: string; currency: string }
  occurredAt: string
  /** The date of the movement's document; a receipt's can be earlier than the day it was posted. */
  documentDate: string
}

/** `from` and `to` are UTC days on the server. */
export async function listMovements(
  range: PeriodRange,
  warehouseId: string,
  cursor: string | null,
  signal: AbortSignal,
): Promise<JournalPage<Movement>> {
  const page = await getJson<{ items: Movement[]; nextCursor: string | null }>(
    withQuery('/api/inventory/movements', { limit: PAGE_SIZE, cursor, from: range.from, to: range.to, warehouseId }),
    signal,
  )
  return { rows: page.items, next: page.nextCursor }
}

/** What a warehouse is to the company. No server rule reads it; a new invoice offers to make a retail buyer for a shop only. */
export const WAREHOUSE_KINDS = ['warehouse', 'shop'] as const

export type WarehouseKind = (typeof WAREHOUSE_KINDS)[number]

export const WAREHOUSE_KIND_LABELS = {
  warehouse: 'warehouse.kind.warehouse',
  shop: 'warehouse.kind.shop',
} as const

export type Warehouse = { id: string; code: string; name: string; isActive: boolean; kind?: WarehouseKind }

export type Unit = { code: string }

export type VatRate = {
  code: string
  /** A JSON number on this endpoint; shown through `formatPercent`, never computed with. */
  percent: number
  category: 'Taxable' | 'Exempt' | 'NotSubject'
  label: string | null
  validFrom: string
  validTo: string | null
  isEnabled: boolean
  isDefault: boolean
}

export const VAT_CATEGORY_LABELS: Record<VatRate['category'], MessageKey> = {
  Taxable: 'journal.vat.taxable',
  Exempt: 'journal.vat.exempt',
  NotSubject: 'journal.vat.notSubject',
}

export type PriceList = {
  id: string
  name: string
  isDefault: boolean
  currency: string
  /** Which of the standard lists it is (`cost` is never a selling list); null or absent for a list the company added. */
  standardKind?: string | null
}

/** A catalog that the server answers whole: one page. */
export async function listAll<Row>(url: string, signal: AbortSignal): Promise<JournalPage<Row>> {
  return { rows: await getJson<Row[]>(url, signal), next: null }
}
