import { vi } from 'vitest'
import { expense, json, TODAY, type Sent } from '../expenses/testing'
import type { Opening, OpeningAdvance, OpeningDebt, Openings, OwnerMoney, Till, TillDay, TillList, Transfer } from './api'

export const till = (warehouseId: string | null, name: string | null, extra: Partial<Till> = {}): Till => ({
  warehouseId,
  name,
  active: true,
  startDate: '2026-12-01',
  balance: '615.00',
  hasMoney: true,
  ...extra,
})

export const TILLS: TillList = {
  rows: [till('w-1', 'Gənclik'), till('w-2', 'Nərimanov', { balance: '495.00' }), till('w-3', 'Yeni', { balance: '0.00', hasMoney: false, startDate: null })],
  total: '1110.00',
  bookBalance: '1110.00',
  currency: 'AZN',
}

export const DAY: TillDay = {
  date: TODAY,
  start: '1100.00',
  sales: '370.00',
  returned: '20.00',
  advancesIn: '50.00',
  advancesBack: '10.00',
  expenses: '35.00',
  supplierPayments: '25.00',
  transfers: '-200.00',
  ownerMoney: '300.00',
  now: '1530.00',
  waiting: { count: 0, amount: '0.00' },
  currency: 'AZN',
}

export const opening = (id: string, extra: Partial<Opening> = {}): Opening => ({
  id,
  method: 'cash',
  warehouseId: 'w-1',
  warehouseName: 'Gənclik',
  date: '2026-12-01',
  amount: '1000.00',
  currency: 'AZN',
  reversesId: null,
  reversedById: null,
  reason: null,
  books: 'posted',
  ...extra,
})

export const debt = (id: string, extra: Partial<OpeningDebt> = {}): OpeningDebt => ({
  id,
  customerId: 'c-1',
  customerName: 'Sahil Market',
  number: 'FS-57',
  documentDate: '2026-11-20',
  dueDate: null,
  entryDate: '2026-12-01',
  amount: '180.00',
  paid: '0.00',
  remaining: '180.00',
  currency: 'AZN',
  books: 'posted',
  ...extra,
})

export const advance = (id: string, extra: Partial<OpeningAdvance> = {}): OpeningAdvance => ({
  id,
  customerId: 'c-1',
  customerName: 'Sahil Market',
  number: 'AV-17',
  documentDate: '2026-11-20',
  entryDate: '2026-12-01',
  amount: '180.00',
  left: '180.00',
  uses: [],
  giveBacks: [],
  currency: 'AZN',
  books: 'posted',
  ...extra,
})

export const transfer = (id: string, extra: Partial<Transfer> = {}): Transfer => ({
  id,
  number: `PK/2026/${id}`,
  date: TODAY,
  fromMethod: 'cash',
  fromWarehouseId: 'w-1',
  fromWarehouseName: 'Gənclik',
  toMethod: 'bank',
  toWarehouseId: null,
  toWarehouseName: null,
  amount: '100.00',
  currency: 'AZN',
  comment: null,
  reversesId: null,
  reversedById: null,
  reason: null,
  books: 'posted',
  createdAt: `${TODAY}T08:00:00Z`,
  ...extra,
})

export const ownerMoney = (id: string, extra: Partial<OwnerMoney> = {}): OwnerMoney => ({
  id,
  number: `SP/2026/${id}`,
  date: TODAY,
  direction: 'in',
  method: 'cash',
  warehouseId: 'w-1',
  warehouseName: 'Gənclik',
  amount: '30.00',
  currency: 'AZN',
  comment: null,
  reversesId: null,
  reversedById: null,
  reason: null,
  books: 'posted',
  createdAt: `${TODAY}T07:00:00Z`,
  ...extra,
})

type Server = {
  debts?: () => OpeningDebt[]
  advances?: () => OpeningAdvance[]
  /** What customer `c-1` owes in all. */
  customer?: () => object
  /** The take a payment belongs to, for its receipt; by default none is told. */
  take?: () => object
  country?: string
  transfers?: Transfer[]
  owner?: OwnerMoney[]
  warehouses?: object[]
  tills?: () => TillList
  day?: Partial<TillDay>
  openings?: () => Openings
  expenses?: object[]
  answer?: (sent: Sent, attempt: number) => Response
}

/** The payments endpoints the two till screens call, with every write and every read kept. */
export function serveTills({
  tills = () => TILLS,
  day,
  openings,
  expenses = [],
  answer,
  debts,
  advances,
  customer,
  take,
  country = 'AZ',
  transfers = [],
  owner = [],
  warehouses = [
    { id: 'w-1', name: 'Gənclik', isActive: true },
    { id: 'w-2', name: 'Nərimanov', isActive: true },
  ],
}: Server = {}) {
  const sent: Sent[] = []
  const reads: string[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = new URL(String(input), window.location.origin)
      if (init?.method === 'POST' || init?.method === 'PUT') {
        const write = {
          method: init.method,
          path: url.pathname,
          body: JSON.parse(String(init.body)) as Record<string, unknown>,
          key: new Headers(init.headers).get('Idempotency-Key'),
        }
        sent.push(write)
        return answer?.(write, sent.length) ?? json(expense('new'), 201)
      }
      reads.push(url.pathname + url.search)
      if (url.pathname.endsWith('/take')) return json(take?.() ?? { customerName: null, amount: '0', stillOwed: null, documents: [] })
      switch (url.pathname) {
        case '/api/payments/tills':
          return json(tills())
        case '/api/payments/tills/today':
          return json({ ...DAY, ...day })
        case '/api/payments/openings':
          return json(openings?.() ?? { startDate: null, currency: 'AZN', rows: [] })
        case '/api/payments/opening-debts':
          return json({ rows: debts?.() ?? [] })
        case '/api/payments/opening-advances':
          return json({ rows: advances?.() ?? [] })
        case '/api/payments/supplier-opening-debts':
          return json({ rows: [] })
        case '/api/payments/customers/c-1/debt':
          return json(customer?.() ?? { total: '0.00', here: '0.00', currency: 'AZN', retailBuyer: false, rows: [], oldAdvance: null })
        case '/api/identity/company':
          return json({ countryCode: country })
        case '/api/sales/vat-status':
          return json({ isVatPayer: false })
        case '/api/payments/expenses':
          return json({ rows: expenses, totals: [], total: '0.00', currency: 'AZN' })
        case '/api/identity/company/calendar':
          return json({ today: TODAY })
        case '/api/inventory/warehouses':
          return json(warehouses)
        case '/api/payments/transfers':
          return json({ rows: transfers })
        case '/api/payments/owner-money':
          return json({ rows: owner })
        case '/api/payments/expense-articles':
          return json({ rows: [{ id: 'a', code: 'transport', name: null, builtIn: true, active: true, forShops: true }] })
        default:
          return json([])
      }
    }),
  )
  return { sent, reads }
}
