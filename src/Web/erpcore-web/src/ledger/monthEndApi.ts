import { draftsWithin, listStockDrafts } from '../inventory/api'
import { getJson } from '../journal/api'
import { INVOICE_PAGE_SIZE, listInvoices } from '../sales/api'

/** One check of the month: the documents' side beside the journal's. Every figure is null without the right to read it. */
export type MonthEndCheck = {
  number: number
  key: string
  documents: string | null
  journal: string | null
  /** `documents` less `journal`. */
  difference: string | null
  matches: boolean | null
}

export type MonthEndAnswer = { month: string; from: string; to: string; currency: string; checks: MonthEndCheck[] }

/** A till with less than nothing in it at the end of the month; no shop and no name for the cash of no shop. */
export type MonthEndTill = { warehouseId: string | null; warehouseName: string | null; balance: string }

/** A till count of the month that did not agree with the program. */
export type MonthEndCount = {
  id: string
  warehouseId: string | null
  warehouseName: string | null
  date: string
  counted: string
  expected: string
  /** `counted` less `expected`. */
  difference: string
  reason: string | null
}

/** The money half of the page also names what is to be looked at before closing. */
export type MonthEndMoneyAnswer = MonthEndAnswer & {
  tillsBelowZero: MonthEndTill[]
  counts: { total: number; differing: MonthEndCount[] }
}

/** Checks 1–4: stock, receivables, sales without VAT and their VAT (permission `ledger.read`). */
export function getMonthEndReports(month: string, signal: AbortSignal): Promise<MonthEndAnswer> {
  return getJson<MonthEndAnswer>(`/api/reporting/month-end?month=${month}`, signal)
}

/** Checks 5–7: cash, bank and cards, money held on orders (permissions `payments.read` and `payments.out`). */
export function getMonthEndMoney(month: string, signal: AbortSignal): Promise<MonthEndMoneyAnswer> {
  return getJson<MonthEndMoneyAnswer>(`/api/payments/month-end?month=${month}`, signal)
}

/** Sales invoices and credit notes dated up to the day and not posted, together and apart. */
export async function countSalesDrafts(to: string, signal: AbortSignal): Promise<{ count: number; invoices: number; returns: number }> {
  const [{ count }, returns] = await Promise.all([
    getJson<{ count: number }>(`/api/sales/invoices/drafts/count?to=${to}`, signal),
    countCreditNoteDrafts(to, signal),
  ])
  return { count, invoices: count - returns, returns }
}

async function countCreditNoteDrafts(to: string, signal: AbortSignal): Promise<number> {
  let count = 0
  let cursor: string | null = null
  for (;;) {
    const page = await listInvoices(cursor, signal, { kind: 'credit_note', status: 'draft', to })
    count += page.length
    if (page.length < INVOICE_PAGE_SIZE) return count
    cursor = page[page.length - 1].id
  }
}

/** Saved receipts and transfers not posted and dated up to the day, the same rows their lists show as drafts. */
export async function countStockDrafts(to: string, signal: AbortSignal): Promise<{ count: number; receipts: number; transfers: number }> {
  const [receipts, transfers] = await Promise.all(
    (['receipt', 'transfer'] as const).map(async (kind) => draftsWithin(await listStockDrafts(kind, '', signal), false, undefined, to).length),
  )
  return { count: receipts + transfers, receipts, transfers }
}

/** Which account each posting role writes to in this company. */
export function listPostingRoles(signal: AbortSignal): Promise<{ role: string; accountCode: string }[]> {
  return getJson<{ role: string; accountCode: string }[]>('/api/ledger/roles', signal)
}

/** Stock counts started up to the day and not posted. Without a page size the server answers up to 500 of them at once. */
export async function countOpenStockCounts(to: string, signal: AbortSignal): Promise<{ count: number }> {
  return { count: (await getJson<unknown[]>(`/api/inventory/counts?status=draft&to=${to}`, signal)).length }
}
