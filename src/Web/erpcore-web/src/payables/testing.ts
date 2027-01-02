import { vi } from 'vitest'
import { json, TODAY, type Sent } from '../expenses/testing'
import { till, TILLS } from '../tills/testing'
import type { Till } from '../tills/api'
import type { ListedSupplierDebt, Payable, Payables, SupplierPayment } from './api'

export const account = (extra: Partial<Payable> = {}): Payable => ({
  supplierId: 's-1',
  supplierName: 'Alfa MMC',
  owed: '1140.00',
  since: '2026-12-01',
  debts: [
    { kind: 'opening', id: 'o-1', number: null, date: '2026-12-01', warehouseName: null, amount: '500.00', paid: '0.00', owed: '500.00' },
    { kind: 'receipt', id: 'r-7', number: 'MD/2026/7', date: '2026-12-05', warehouseName: 'Gənclik', amount: '340.00', paid: '0.00', owed: '340.00' },
    { kind: 'receipt', id: 'r-9', number: 'MD/2026/9', date: '2026-12-10', warehouseName: 'Gənclik', amount: '300.00', paid: '0.00', owed: '300.00' },
  ],
  currency: 'AZN',
  ...extra,
})

export const LIST: Payables = {
  total: '1460.00',
  suppliers: 2,
  rows: [
    { supplierId: 's-1', supplierName: 'Alfa MMC', receipts: 2, since: '2026-12-01', owed: '1140.00' },
    { supplierId: 's-2', supplierName: 'Şirin Süd', receipts: 1, since: '2026-12-08', owed: '200.00' },
    { supplierId: null, supplierName: null, receipts: 3, since: '2026-12-02', owed: '120.00' },
  ],
  currency: 'AZN',
}

export const supplierPayment = (id: string, extra: Partial<SupplierPayment> = {}): SupplierPayment => ({
  id,
  number: `TO/2026/${id}`,
  date: '2026-12-10',
  supplierId: 's-1',
  supplierName: 'Alfa MMC',
  method: 'cash',
  warehouseId: 'w-1',
  warehouseName: 'Gənclik',
  amount: '800.00',
  currency: 'AZN',
  comment: null,
  reversesId: null,
  reversedById: null,
  reason: null,
  books: 'posted',
  ...extra,
})

export const supplierDebt = (id: string, extra: Partial<ListedSupplierDebt> = {}): ListedSupplierDebt => ({
  id,
  supplierId: 's-1',
  supplierName: 'Alfa MMC',
  entryDate: '2026-12-01',
  amount: '500.00',
  paid: '0.00',
  remaining: '500.00',
  currency: 'AZN',
  books: 'posted',
  ...extra,
})

type Server = {
  list?: () => Payables | Response
  payable?: () => Payable | Response
  payments?: SupplierPayment[]
  debts?: () => ListedSupplierDebt[]
  vatPayer?: boolean
  answer?: (sent: Sent, attempt: number) => Response
  tills?: Till[]
  /** The whole period added up by method, by the query asked; without it both methods are zero. */
  totals?: (query: URLSearchParams) => unknown
}

const noTotals = {
  currency: 'AZN',
  count: 0,
  total: '0.00',
  methods: [
    { method: 'cash', count: 0, amount: '0.00' },
    { method: 'bank', count: 0, amount: '0.00' },
  ],
}

const answered = (body: unknown) => (body instanceof Response ? body : json(body))

/** The endpoints the supplier money screens call, with every write and every read kept. One shop unless `tills` names more, so no till is asked. */
export function serveSuppliers({
  list = () => LIST,
  payable = () => account(),
  payments = [],
  debts = () => [],
  vatPayer = false,
  answer,
  tills = [till('w-1', 'Gənclik', { balance: '1450.00' })],
  totals = () => noTotals,
}: Server = {}) {
  const sent: Sent[] = []
  const reads: string[] = []
  /** The query of each read of the payments, as it was asked. */
  const pages: string[] = []
  /** The query of each read of the totals. */
  const sums: string[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = new URL(String(input), window.location.origin)
      if (init?.method === 'POST') {
        const write = {
          method: init.method,
          path: url.pathname,
          body: JSON.parse(String(init.body)) as Record<string, unknown>,
          key: new Headers(init.headers).get('Idempotency-Key'),
        }
        sent.push(write)
        return answer?.(write, sent.length) ?? json(supplierPayment('1', { date: TODAY }), 201)
      }
      reads.push(url.pathname)
      switch (url.pathname) {
        case '/api/payments/payables':
          return answered(list())
        case '/api/payments/payables/s-1':
          return answered(payable())
        case '/api/payments/supplier-payments': {
          // Pages as the server cuts them: the mark is where the next one starts.
          pages.push(url.search)
          const limit = Number(url.searchParams.get('limit') ?? payments.length)
          const start = Number(url.searchParams.get('cursor') ?? 0)
          const response = json({ rows: payments.slice(start, start + limit) })
          if (start + limit < payments.length) response.headers.set('Next-Cursor', String(start + limit))
          return response
        }
        case '/api/payments/supplier-payments/totals':
          sums.push(url.search)
          return answered(totals(url.searchParams))
        case '/api/payments/supplier-opening-debts':
          return json({ rows: debts() })
        case '/api/payments/tills':
          return json({ ...TILLS, rows: tills })
        case '/api/inventory/warehouses':
          return json(tills.map((row) => ({ id: row.warehouseId, name: row.name, isActive: true })))
        case '/api/identity/company/calendar':
          return json({ today: TODAY })
        case '/api/sales/vat-status':
          return json({ isVatPayer: vatPayer })
        default:
          return json([])
      }
    }),
  )
  return { sent, reads, pages, sums }
}

/** The screen's text with the separators of a sum as plain spaces. */
export const text = (element: Element | null | undefined) => element?.textContent?.replace(/\s/g, ' ') ?? ''
