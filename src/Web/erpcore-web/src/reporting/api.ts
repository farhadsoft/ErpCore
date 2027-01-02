import { addDecimals } from '../journal/decimal'
import { formatAmount, formatMoney, type DisplayFormat } from '../i18n/format'
import { apiFetch } from '../auth/apiFetch'
import { ProblemError, readProblem } from '../metadata/api'
import type { MessageKey } from '../i18n/locale'
import type { Split } from '../series/parts'

/** The reconciliation the API sends with every report; amounts are decimal strings, as everywhere else on the wire. */
export interface Reconciliation {
  matches: boolean
  subLedger: string
  ledger: string
  difference: string
  pendingPostings: number
  unresolvedFailures: number
  notPostedToLedger: string
  currency: string
  note: string | null
}

/** Backend reconciliation-note codes; the API returns a code, the page owns the wording. */
export const reconciliationNotes: Record<string, MessageKey> = {
  'reconciliation.unfiltered_only': 'reports.note.unfilteredOnly',
}

/** The note sentence for a code; an unknown code shows itself rather than silently vanishing. */
export function noteText(code: string | null, translate: (key: MessageKey) => string): string | null {
  if (!code) return null
  const key = reconciliationNotes[code]
  return key ? translate(key) : code
}

export interface SalesRow {
  key: string
  label: string
  net: string
  vat: string
  gross: string
  /** Null where the row adds products of different units. */
  quantity: string | null
  unit: string | null
}

export interface SalesReport {
  from: string
  to: string
  groupBy: string
  currency: string
  rows: SalesRow[]
  nextCursor: string | null
  totals: { net: string; vat: string; gross: string; quantity: string | null; unit: string | null }
  reconciliation: Reconciliation
}

/** Which of the two comes first: the group of the stock report, with the other one in its detail rows. */
export type StockGrouping = 'warehouse' | 'product'

/** The quantities held for open orders and what is left: today's state only, so null on a past date. */
export interface StockReservation {
  reserved: string | null
  free: string | null
}

export interface StockRow extends StockReservation, Split {
  /** Null for goods reserved by orders that name no warehouse. */
  warehouseId: string | null
  warehouseName: string
  productId: string
  productName: string
  quantity: string
  unit: string | null
  /** Null without the right to see costs, as are the other money figures of this report. */
  value: string | null
  /** Set only on goods on the way: in no warehouse, going to the warehouse above, to receive them or back to the sender. */
  onTheWay?: WayDirection | null
}

export type WayDirection = 'to' | 'back'

/** The server's subtotal of the goods on the way to one warehouse in one direction, or of all of them. */
export interface WayTotal {
  warehouseId: string | null
  warehouseName: string | null
  onTheWay: WayDirection | null
  /** Null where the products are in different units. */
  quantity: string | null
  unit: string | null
  value: string | null
}

/** The grouped stock report: every group's subtotal and the grand total are summed by the server, never here. */
export interface StockReport {
  asOf: string
  currency: string
  groupBy: StockGrouping
  rows: StockRow[]
  /** A null id is the group of reservations without a warehouse. */
  groups: (StockReservation & { id: string | null; name: string; quantity: string | null; unit: string | null; value: string | null })[]
  /** Null where the rows are in different units, as are the reserved and free totals. */
  totalQuantity: string | null
  totalUnit: string | null
  totalValue: string | null
  totalReserved: string | null
  totalFree: string | null
  nextCursor: string | null
  onTheWayGroups?: WayTotal[]
  onTheWayTotal?: WayTotal | null
  /** False under a warehouse filter: the total above then leaves the goods on the way out. */
  onTheWayInTotal?: boolean
}

export interface ReceivablesReport {
  asOf: string
  currency: string
  rows: {
    customerId: string
    customerName: string
    current: string
    days1To30: string
    days31To60: string
    days61To90: string
    over90: string
    creditBalance: string
    total: string
  }[]
  nextCursor: string | null
  totals: {
    current: string
    days1To30: string
    days31To60: string
    days61To90: string
    over90: string
    creditBalance: string
    total: string
  }
  reconciliation: Reconciliation
  /** What is left of the advances from before ErpCore; no figure above is less for it. */
  oldAdvances: { total: string; rows: { customerId: string; customerName: string; amount: string }[] }
}

export interface Dashboard {
  today: string
  currency: string
  sales: {
    thisMonth: string | null
    lastMonth: string | null
    trend: { month: string; amount: string }[]
    /** The largest customers of the month by sales without VAT, and what the others bought together. */
    top?: { rows: { customerId: string; name: string; net: string }[]; others: number; othersNet: string; total: string } | null
  } | null
  receivables: { open: string | null; overdue: string | null } | null
  /** The value is null without the right to see costs. */
  stock: { value: string | null; outOfStockProducts: number | null; onTheWay?: WayTotal[] } | null
  /** Today by shop, not for a past month. The sales or the money are null without the right to them; a null shop is none named. */
  day?: {
    sales: string | null
    money: string | null
    shops: { warehouseId: string | null; name: string | null; sales: string | null; money: string | null }[]
  } | null
}

async function read<T>(path: string, signal?: AbortSignal): Promise<T> {
  const response = await apiFetch(path, { signal })
  if (!response.ok) {
    throw await readProblem(response)
  }

  return (await response.json()) as T
}

/** How long to wait before a further page is asked for again after a busy answer. */
const BUSY_WAITS_MS = [2000, 5000, 10000]

function pause(ms: number, signal?: AbortSignal): Promise<void> {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(resolve, ms)
    signal?.addEventListener(
      'abort',
      () => {
        clearTimeout(timer)
        reject(signal.reason)
      },
      { once: true },
    )
  })
}

/**
 * A further page of a report: there is one only above the row cap of the whole report (`all=true`). Each page takes its own turn
 * on the server (ERPCO-738), so a busy answer is asked again a few times: one of them must not lose the pages already read.
 */
async function readNextPage<T>(path: string, signal?: AbortSignal): Promise<T> {
  for (const wait of BUSY_WAITS_MS) {
    try {
      return await read<T>(path, signal)
    } catch (cause) {
      if (!(cause instanceof ProblemError) || cause.code !== 'app.report_busy') throw cause
      await pause(wait, signal)
    }
  }

  return read<T>(path, signal)
}

/** The figures as of a date; without one, today. */
export function getDashboard(signal?: AbortSignal, asOf?: string): Promise<Dashboard> {
  return read<Dashboard>(asOf ? `/api/reporting/dashboard?asOf=${asOf}` : '/api/reporting/dashboard', signal)
}

/** Today by shop on its own, without waiting for the other figures; for a member who may read both the sales and the money. */
export function getShopsDay(signal?: AbortSignal): Promise<{ today: string; currency: string; day: NonNullable<Dashboard['day']> }> {
  return read('/api/reporting/dashboard/day', signal)
}

/** The two ids a report can be narrowed to; an empty one is no filter and is not sent. */
export interface PartyProductFilter {
  customerId?: string
  productId?: string
}

/** The parameters of the sales report and of its downloads: the period, the grouping and the picked customer and product. */
export function salesQuery(from: string, to: string, groupBy: string, filter: PartyProductFilter = {}): URLSearchParams {
  const query = new URLSearchParams({ groupBy })
  // An empty date is left out: the server then takes its own, and refuses `from=`.
  if (from) query.set('from', from)
  if (to) query.set('to', to)
  if (filter.customerId) query.set('customerId', filter.customerId)
  if (filter.productId) query.set('productId', filter.productId)
  return query
}

export function getSalesReport(
  from: string,
  to: string,
  groupBy: string,
  signal?: AbortSignal,
  filter: PartyProductFilter = {},
): Promise<SalesReport> {
  return read<SalesReport>(`/api/reporting/sales?${salesQuery(from, to, groupBy, filter)}`, signal)
}

/**
 * The whole report, in one turn: a group must not show only some of its rows. The subtotals are complete on each page. The comparison
 * with the journal reads the whole history, so it is left out here and asked for once the rows are in (`getStockReconciliation`).
 */
export async function getStockReport(settings: URLSearchParams, signal?: AbortSignal): Promise<StockReport> {
  const query = new URLSearchParams(settings)
  query.set('reconciliation', 'false')
  query.set('all', 'true')
  const report = await read<StockReport>(`/api/reporting/stock?${query}`, signal)
  const rows = [...report.rows]
  let cursor = report.nextCursor
  while (cursor) {
    const parameters = new URLSearchParams(query)
    parameters.set('cursor', cursor)
    const page = await readNextPage<StockReport>(`/api/reporting/stock?${parameters}`, signal)
    rows.push(...page.rows)
    cursor = page.nextCursor
  }

  return { ...report, rows, nextCursor: null }
}

/** The company's stock value against the journal at a date; null without the right to see costs. */
export async function getStockReconciliation(asOf: string, signal?: AbortSignal): Promise<Reconciliation | null> {
  const query = asOf ? `?asOf=${asOf}` : ''
  const answer = await read<{ reconciliation: Reconciliation | null }>(`/api/reporting/stock/reconciliation${query}`, signal)
  return answer.reconciliation
}

/** The parameters of the receivables report and of its downloads: the date and the picked customer. */
export function receivablesQuery(asOf: string, customerId = ''): URLSearchParams {
  const query = new URLSearchParams()
  if (asOf) query.set('asOf', asOf)
  if (customerId) query.set('customerId', customerId)
  return query
}

export function getReceivablesReport(asOf: string, signal?: AbortSignal, customerId = ''): Promise<ReceivablesReport> {
  return read<ReceivablesReport>(`/api/reporting/receivables?${receivablesQuery(asOf, customerId)}`, signal)
}

/** The download links a report page offers; the browser sends the session cookie, and the host answers the file. */
export function exportLink(report: 'sales' | 'stock' | 'receivables', format: 'csv' | 'xlsx', query: URLSearchParams): string {
  const parameters = new URLSearchParams(query)
  parameters.set('format', format)
  return `/api/reporting/${report}/export?${parameters}`
}

/** A list's export route, and the permission that reads the list. */
export interface ListExport {
  path: string
  read: string
}

export const LIST_EXPORTS = {
  warehouses: { path: '/api/inventory/warehouses/export', read: 'inventory.read' },
  movements: { path: '/api/inventory/movements/export', read: 'inventory.read' },
  counts: { path: '/api/inventory/counts/export', read: 'inventory.read' },
  payments: { path: '/api/payments/payments/export', read: 'payments.read' },
  priceLists: { path: '/api/catalog/price-lists/export', read: 'catalog.read' },
  vatRates: { path: '/api/catalog/vat-rates/export', read: 'catalog.read' },
  orders: { path: '/api/sales/orders/export', read: 'sales.read' },
  invoices: { path: '/api/sales/invoices/export', read: 'sales.read' },
} satisfies Record<string, ListExport>

/** Entities a module stores are read with that module's permission, every other one with the metadata record permission. */
const MODULE_ENTITIES: Record<string, string> = { customer: 'parties.read', supplier: 'parties.read', product: 'catalog.read' }

/** The records of one entity. */
export function recordExport(entity: string): ListExport {
  return { path: `/api/metadata/records/${entity}/export`, read: MODULE_ENTITIES[entity] ?? 'metadata.records.read' }
}

/** The download link of a list: the filters the screen shows that have a value, then the format. */
export function listExportLink(
  list: ListExport,
  format: 'csv' | 'xlsx',
  filters: Record<string, string | null | undefined> = {},
): string {
  const parameters = new URLSearchParams()
  for (const [name, value] of Object.entries(filters)) {
    if (value) parameters.set(name, value)
  }

  parameters.set('format', format)
  return `${list.path}?${parameters}`
}

/**
 * The reconciliation of the tab the reader actually sees. The three reports are cached in separate states, so a plain `??` chain
 * would show the sales reconciliation under the stock tab whenever stock was still loading.
 */
export function activeReconciliation(
  tab: 'sales' | 'stock' | 'receivables',
  reports: {
    sales?: { reconciliation: Reconciliation } | null
    stock?: { reconciliation: Reconciliation | null } | null
    receivables?: { reconciliation: Reconciliation } | null
  },
): Reconciliation | null {
  return reports[tab]?.reconciliation ?? null
}

/** The sentence the banner needs: a catalog key and the values that go into it. */
export interface Banner {
  key: MessageKey
  values: Record<string, string | number>
}

/**
 * The banner under a report: a posting in flight, a refusal to fix, or a real difference. A pending posting that also shows a
 * difference is named as in flight first, because that is what it is; the difference disappears once the ledger catches up.
 */
export function reconciliationBanner(reconciliation: Reconciliation, format: DisplayFormat): Banner | null {
  const { currency } = reconciliation
  if (reconciliation.unresolvedFailures > 0) {
    return { key: 'reports.banner.failed', values: { count: reconciliation.unresolvedFailures } }
  }

  if (reconciliation.pendingPostings > 0) {
    return { key: 'reports.banner.pending', values: { count: reconciliation.pendingPostings } }
  }

  if (!reconciliation.matches) {
    return { key: 'reports.banner.difference', values: { difference: amount(reconciliation.difference, format), currency } }
  }

  // Numeric, not string: the wire renders a zero amount with whatever scale the decimal carries ("0", "0.0", "0.00").
  if (Number(reconciliation.notPostedToLedger) !== 0) {
    return { key: 'reports.banner.notPosted', values: { amount: amount(reconciliation.notPostedToLedger, format), currency } }
  }

  return null
}

/** A line above a report: how loud it is, what it says and, for a difference, a heading over that. */
export interface ReconciliationLine {
  tone: 'match' | 'calm' | 'warn'
  heading?: Banner
  text: Banner
  /** Month end is where the reader of the journal goes on from here. */
  monthEnd?: true
}

/**
 * The stock tab's line (GH #42): stock value against the journal's inventory account. Refused and pending postings come first, as
 * everywhere. A count is blamed only when the whole difference is the count amount, because other things can make one too. A
 * filtered report has no comparison: these figures are the whole company's while the table is not. Who reads the journal is not
 * told to try later or to ask the accountant: they get Month end (decision 224).
 */
export function stockReconciliationLine(
  reconciliation: Reconciliation,
  format: DisplayFormat,
  filtered: boolean,
  readsJournal = false,
): ReconciliationLine | null {
  const { currency, matches, subLedger, ledger, difference, notPostedToLedger } = reconciliation
  if (reconciliation.unresolvedFailures > 0 || reconciliation.pendingPostings > 0) {
    return { tone: 'warn', text: reconciliationBanner(reconciliation, format)! }
  }

  if (filtered) return null

  const money = (value: string) => amount(value, format)
  if (matches) {
    return { tone: 'match', text: { key: 'reports.stock.ledger.matches', values: { stock: money(subLedger), currency } } }
  }

  // Exact decimal strings: what is left once the count amount is taken out of the difference.
  const rest = addDecimals([difference, notPostedToLedger.startsWith('-') ? notPostedToLedger.slice(1) : `-${notPostedToLedger}`])
  const values = {
    stock: money(subLedger),
    ledger: money(ledger),
    diff: money(difference),
    counts: money(notPostedToLedger),
    rest: money(rest ?? difference),
    currency,
  }
  const counted = Number(notPostedToLedger) !== 0

  const onward = readsJournal ? { monthEnd: true as const } : {}
  if (counted && Number(rest) === 0) {
    return {
      tone: 'calm',
      heading: { key: 'reports.stock.ledger.countsTitle', values },
      text: { key: readsJournal ? 'reports.stock.ledger.counts.journal' : 'reports.stock.ledger.counts', values },
      ...onward,
    }
  }

  const found = counted ? 'reports.stock.ledger.partly' : 'reports.stock.ledger.unexplained'
  return {
    tone: 'warn',
    heading: { key: 'reports.stock.ledger.differsTitle', values },
    text: { key: readsJournal ? `${found}.journal` : found, values },
    ...onward,
  }
}

/**
 * A wire amount as the display format prints it, with its currency when given (a KPI) or without (a report column). It delegates
 * to the one shared formatter: the wire's exact string, never a float.
 */
export function amount(value: string, format: DisplayFormat, currency?: string): string {
  return currency ? formatMoney(value, currency, format) : formatAmount(value, format)
}

/** A line of Income by product (ERPCO-601). `cost` and `income` are null as the server leaves them: no price, or a service. */
export interface IncomeRow {
  productId: string
  name: string
  code: string
  unit: string | null
  quantity: string | null
  sales: string
  cost: string | null
  income: string | null
  noPrice: boolean
}

/** What the reports by product share: one page of lines, and totals that cover the whole report or search. */
export interface ProductPage<Row, Totals> {
  from: string
  to: string
  currency: string
  showVat: boolean
  rows: Row[]
  rowCount: number
  nextCursor: string | null
  totals: Totals
  /** Sent with the first page of the whole company's report only. */
  reconciliation: Reconciliation | null
}

export interface IncomeTotals {
  unit: string | null
  quantity: string | null
  sales: string
  cost: string
  income: string
  noPriceProducts: number
  leftOutSales: string
}

export interface IncomeReport extends ProductPage<IncomeRow, IncomeTotals> {
  /** Null when the sales are compared with their booked cost. */
  priceListId: string | null
  priceListName: string | null
}

export function getIncomeReport(query: URLSearchParams, signal?: AbortSignal): Promise<IncomeReport> {
  return read<IncomeReport>(`/api/reporting/income-by-product?${query}`, signal)
}

export function incomeExportLink(format: 'csv' | 'xlsx', query: URLSearchParams): string {
  const parameters = new URLSearchParams(query)
  parameters.set('format', format)
  return `/api/reporting/income-by-product/export?${parameters}`
}

/** `net` and `vat` are null when the report has no VAT: the company is no payer and charged none. */
export interface ProductSalesAmounts {
  unit: string | null
  quantity: string | null
  net: string | null
  vat: string | null
  gross: string
}

export interface ProductSalesRow extends ProductSalesAmounts {
  productId: string
  name: string
  code: string
}

export type ProductSalesReport = ProductPage<ProductSalesRow, ProductSalesAmounts>

export function getProductSales(query: URLSearchParams, signal?: AbortSignal): Promise<ProductSalesReport> {
  return read<ProductSalesReport>(`/api/reporting/sales-by-product?${query}`, signal)
}

export function productSalesExportLink(format: 'csv' | 'xlsx', query: URLSearchParams): string {
  const parameters = new URLSearchParams(query)
  parameters.set('format', format)
  return `/api/reporting/sales-by-product/export?${parameters}`
}
