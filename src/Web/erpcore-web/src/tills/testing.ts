import { vi } from 'vitest'
import { expense, json, TODAY, type Sent } from '../expenses/testing'
import type { Opening, Openings, Till, TillDay, TillList } from './api'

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
  now: '1455.00',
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

type Server = {
  tills?: () => TillList
  day?: Partial<TillDay>
  openings?: () => Openings
  expenses?: object[]
  answer?: (sent: Sent, attempt: number) => Response
}

/** The payments endpoints the two till screens call, with every write and every read kept. */
export function serveTills({ tills = () => TILLS, day, openings, expenses = [], answer }: Server = {}) {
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
      switch (url.pathname) {
        case '/api/payments/tills':
          return json(tills())
        case '/api/payments/tills/today':
          return json({ ...DAY, ...day })
        case '/api/payments/openings':
          return json(openings?.() ?? { startDate: null, currency: 'AZN', rows: [] })
        case '/api/payments/expenses':
          return json({ rows: expenses, totals: [], total: '0.00', currency: 'AZN' })
        case '/api/identity/company/calendar':
          return json({ today: TODAY })
        case '/api/inventory/warehouses':
          return json([
            { id: 'w-1', name: 'Gənclik', isActive: true },
            { id: 'w-2', name: 'Nərimanov', isActive: true },
          ])
        case '/api/payments/expense-articles':
          return json({ rows: [{ id: 'a', code: 'transport', name: null, builtIn: true, active: true, forShops: true }] })
        default:
          return json([])
      }
    }),
  )
  return { sent, reads }
}
