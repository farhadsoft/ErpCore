import { vi } from 'vitest'

export const TODAY = '2026-12-25'

export const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

export const refusal = (code: string, status = 400) => json({ title: code, status, code }, status)

export const expense = (id: string, extra: object = {}) => ({
  id,
  number: `XM/2026/${id}`,
  date: '2026-12-24',
  category: 'transport',
  categoryName: null,
  method: 'cash',
  amount: '35.00',
  currency: 'AZN',
  warehouseId: 'w-1',
  warehouseName: 'Gənclik',
  comment: null,
  reversesId: null,
  reversedById: null,
  reason: null,
  books: 'posted',
  createdBy: 'u-me',
  ...extra,
})

export const article = (code: string, extra: object = {}) => ({
  id: `a-${code}`,
  code,
  name: null,
  builtIn: true,
  active: true,
  forShops: false,
  ...extra,
})

export const ARTICLES = [
  article('rent'),
  article('salary'),
  article('transport', { forShops: true }),
  article('own-1', { name: 'Çay və su', builtIn: false }),
  article('own-2', { name: 'Köhnə maddə', builtIn: false, active: false }),
]

export const SHOPS = [
  { id: 'w-1', name: 'Gənclik', isActive: true },
  { id: 'w-2', name: 'Nərimanov', isActive: true },
]

export type Sent = { method: string; path: string; body: Record<string, unknown>; key: string | null }

type Server = {
  rows?: object[] | (() => object[])
  articles?: () => object[]
  shops?: object[]
  /** Answers each write; the default records it. */
  answer?: (sent: Sent, attempt: number) => Response
}

/** The payments endpoints the expense screens call, with every write and every list read kept. */
export function serve({ rows = [], articles = () => ARTICLES, shops = SHOPS, answer }: Server = {}) {
  const sent: Sent[] = []
  const reads: URL[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = new URL(String(input), window.location.origin)
      const path = url.pathname
      if (init?.method === 'POST' || init?.method === 'PUT') {
        const write = {
          method: init.method,
          path,
          body: JSON.parse(String(init.body)) as Record<string, unknown>,
          key: new Headers(init.headers).get('Idempotency-Key'),
        }
        sent.push(write)
        return answer?.(write, sent.length) ?? json(expense('new', { ...write.body, date: TODAY }), 201)
      }
      if (path === '/api/payments/expenses' || path === '/api/payments/shop-expenses') {
        reads.push(url)
        return json({
          rows: typeof rows === 'function' ? rows() : rows,
          totals: [
            { category: 'transport', categoryName: null, amount: '1035.00' },
            { category: 'own-1', categoryName: 'Çay və su', amount: '12.50' },
          ],
          total: '1047.50',
          currency: 'AZN',
        })
      }
      if (path === '/api/payments/expense-articles') return json({ rows: articles() })
      if (path === '/api/payments/shop-expenses/articles') {
        return json({ rows: articles().map((row) => ({ ...row, id: undefined })) })
      }
      if (path === '/api/identity/company/calendar') return json({ today: TODAY })
      if (path === '/api/inventory/warehouses') return json(shops)
      return json([])
    }),
  )
  return { sent, reads }
}
