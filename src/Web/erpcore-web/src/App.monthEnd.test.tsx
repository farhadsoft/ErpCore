import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from './App'
import { resetSessionHold } from './auth/sessionHold'
import { LocaleProvider } from './i18n/LocaleProvider'
import { MonthEnd } from './ledger/MonthEnd'
import az from './locales/az.json'
import en from './locales/en.json'
import { DAY, TILLS } from './tills/testing'
import { resetUnsavedChanges } from './unsaved'

// This file renders the whole shell; see App.unsaved.test.tsx for why its limit is longer.
vi.setConfig({ testTimeout: 15_000 })

/* Decision 210 (ERPCO-952): the month is chosen once, the seven checks stand side by side, and each side opens where it comes from. */

const account = vi.hoisted(() => ({ permissions: ['*'] as string[] }))

vi.mock('./auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({
    user: { userId: 'u-1', email: 'accountant@demo.example.com', tenantId: 't-a', permissions: account.permissions },
  }),
}))
vi.mock('./auth/TenantSwitcher', () => ({ TenantSwitcher: () => null }))
vi.mock('./pages/HomePage', () => ({ HomePage: () => <p>page:home</p> }))

function memoryStorage(): Storage {
  const items = new Map<string, string>()
  return {
    get length() {
      return items.size
    },
    clear: () => items.clear(),
    getItem: (key) => items.get(key) ?? null,
    key: (index) => [...items.keys()][index] ?? null,
    removeItem: (key) => void items.delete(key),
    setItem: (key, value) => void items.set(key, String(value)),
  }
}

const check = (number: number, documents: string, journal = documents) => ({
  number,
  key: `check-${number}`,
  documents,
  journal,
  difference: documents === journal ? '0.00' : '20.00',
  matches: documents === journal,
})

const answer = (checks: ReturnType<typeof check>[]) => ({ month: '2026-12', from: '2026-12-01', to: '2026-12-31', currency: 'AZN', checks })

// The role names the server answers with: revenue is two roles, never a plain `revenue`.
const roleList = (map: Record<string, string>) => Object.entries(map).map(([role, accountCode]) => ({ role, accountCode }))

const AZ_ROLES = {
  inventory: '205',
  receivables: '211',
  revenue_goods: '601',
  revenue_services: '601',
  vat_output: '521',
  cash: '221',
  bank: '223',
  customer_advances: '543',
}

let roles = roleList(AZ_ROLES)

const ANSWERS: Record<string, unknown> = {
  '/api/identity/company/calendar': { timeZone: 'Asia/Baku', today: '2026-12-23', closedUntil: '2026-11-30' },
  '/api/reporting/month-end': answer([check(1, '1500.00'), check(2, '320.00', '300.00'), check(3, '900.00'), check(4, '162.00')]),
  '/api/payments/month-end': {
    ...answer([check(5, '700.00'), check(6, '40.00'), check(7, '50.00')]),
    tillsBelowZero: [],
    counts: { total: 0, differing: [] },
  },
  // Three invoices and one credit note.
  '/api/sales/invoices/drafts/count': { count: 4 },
  '/api/identity/company': { name: 'Nümunə MMC', taxId: '1234567891' },
  '/api/ledger/unposted': { total: 1, documents: [] },
  '/api/ledger/posting-failures': [],
  '/api/payments/tills': TILLS,
  '/api/payments/tills/today': DAY,
  // The expenses screen a link opens reads its categories: an object with rows, not the empty list of the rest.
  '/api/payments/expense-articles': { rows: [] },
}

const stockDraft = (id: string, kind: 'receipt' | 'transfer', savedOn: string, deletionMarked = false) => ({
  id,
  kind,
  warehouseId: 'w-1',
  targetWarehouseId: kind === 'transfer' ? 'w-2' : null,
  savedOn,
  ageDays: 0,
  old: false,
  deletionMarked,
  version: 1,
  lineCount: 1,
})

// Up to the end of December: two receipts and one transfer. Up to the end of November: one receipt. A marked one is never counted.
const STOCK_DRAFTS = [
  stockDraft('r-nov', 'receipt', '2026-11-30'),
  stockDraft('r-dec', 'receipt', '2026-12-31'),
  stockDraft('r-marked', 'receipt', '2026-11-10', true),
  stockDraft('t-dec', 'transfer', '2026-12-05'),
]

// What the linked screens ask for is what is checked; it is never answered, so no screen needs its whole data here.
const ASKED_ONLY =
  /^\/api\/(reporting\/(stock|receivables|sales)$|sales\/invoices$|inventory\/documents$|payments\/(payments|expenses|supplier-payments|transfers|till-counts|openings|advances\/held)$|ledger\/accounts\/[^/]+\/entries$)/

let asked: URL[] = []
// The count of draft returns reads the same address as their list, so it is answered until a test follows a link.
let following = false
let draftReturns = 1
// No sales draft is dated up to this day.
let noSalesDraftUpTo = ''

const json = (body: unknown) => new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })

function show() {
  render(
    <LocaleProvider initialLocale="az" initialMessages={{ ...en, ...az }} storage={memoryStorage()}>
      <App />
    </LocaleProvider>,
  )
}

async function openMonthEnd() {
  show()
  // The section bar is first; the phone menu repeats it.
  fireEvent.click((await screen.findAllByRole('button', { name: az['nav.section.reports'] }))[0])
  fireEvent.click(screen.getByRole('button', { name: az['nav.item.monthEnd'] }))
  await screen.findByText(az['monthEnd.byDocuments'], { selector: 'th' })
}

const page = () => document.querySelector<HTMLElement>('.month-end')!
const beforeClosing = (name: string | RegExp) => () =>
  within(page().querySelector<HTMLElement>('.month-end-todo')!).getByRole('button', { name })
const row = (number: number) => page().querySelectorAll<HTMLElement>('.month-end-checks tbody tr')[number - 1]
const cells = (number: number) => Array.from(row(number).querySelectorAll('td')).map((cell) => cell.textContent?.replace(/\s/g, ' '))
const requests = (path: string) => asked.filter((url) => url.pathname === path).map((url) => Object.fromEntries(url.searchParams))

describe('Month end (ERPCO-952)', () => {
  beforeEach(() => {
    account.permissions = ['*']
    asked = []
    roles = roleList(AZ_ROLES)
    following = false
    draftReturns = 1
    noSalesDraftUpTo = ''
    localStorage.clear()
    sessionStorage.clear()
    resetUnsavedChanges()
    vi.stubGlobal(
      'matchMedia',
      () => ({ matches: false, addEventListener: vi.fn(), removeEventListener: vi.fn(), addListener: vi.fn(), removeListener: vi.fn() }),
    )
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        const url = new URL(String(input), 'http://localhost')
        asked.push(url)
        if (noSalesDraftUpTo && url.searchParams.get('to') === noSalesDraftUpTo) {
          if (url.pathname === '/api/sales/invoices/drafts/count') return json({ count: 0 })
          if (url.searchParams.get('kind') === 'credit_note') return json([])
        }
        if (!following && url.pathname === '/api/sales/invoices' && url.searchParams.get('kind') === 'credit_note') {
          const read = Number(url.searchParams.get('cursor')?.slice(3) ?? 0)
          return json(Array.from({ length: Math.min(50, draftReturns - read) }, (_, i) => ({ id: `cn-${read + i + 1}` })))
        }
        if (url.pathname === '/api/inventory/documents/drafts')
          return json({ items: STOCK_DRAFTS.filter((draft) => draft.kind === url.searchParams.get('kind')), nextCursor: null })
        if (ASKED_ONLY.test(url.pathname)) return new Promise<Response>(() => {})
        const body = url.pathname === '/api/ledger/roles' ? roles : (ANSWERS[url.pathname] ?? [])
        return json(body)
      }),
    )
  })
  afterEach(() => {
    cleanup()
    resetSessionHold()
    vi.unstubAllGlobals()
  })

  it.each([
    ['2027-01-15', '2026-11-30', '2026-12'],
    ['2027-01-05', '2026-12-31', '2027-01'],
    ['2027-01-16', '2026-11-30', '2027-01'],
    ['2027-01-05', null, '2026-12'],
  ])('opens on %s, closed until %s, at the month %s (decision 224)', async (today, closedUntil, month) => {
    const calendar = ANSWERS['/api/identity/company/calendar']
    ANSWERS['/api/identity/company/calendar'] = { timeZone: 'Asia/Baku', today, closedUntil }
    try {
      await openMonthEnd()
      expect(requests('/api/reporting/month-end')).toEqual([{ month }])
    } finally {
      ANSWERS['/api/identity/company/calendar'] = calendar
    }
  })

  it('sets the seven checks side by side, a difference marked, and says what is left before closing', async () => {
    await openMonthEnd()

    expect(requests('/api/reporting/month-end')).toEqual([{ month: '2026-12' }])
    expect(requests('/api/payments/month-end')).toEqual([{ month: '2026-12' }])
    expect(page().querySelectorAll('.month-end-checks tbody tr')).toHaveLength(7)
    expect(cells(1)[2]).toBe('1 500,00')
    expect(cells(1)[4]).toBe('1 500,00')
    expect(cells(1)[5]).toBe(`✓ ${az['monthEnd.matches']}`)
    expect(cells(2)[2]).toBe('320,00')
    expect(cells(2)[4]).toBe('300,00')
    expect(cells(2)[5]).toBe('✕ Fərq 20,00')
    expect(row(2).classList.contains('month-end-differs')).toBe(true)
    expect(within(page()).getByText('· 1 fərq var')).toBeTruthy()
    expect(within(page()).queryByText(/hamısı uyğundur/)).toBeNull()
    expect(within(page()).getByText(az['monthEnd.differs'])).toBeTruthy()

    // Each list's link says how many of the line's drafts are in it.
    await within(page()).findByText('Qaralama satış sənədləri: 4')
    await within(page()).findByText('Qaralama anbar sənədləri: 3')
    for (const [name, n] of [
      [az['nav.item.salesDocuments'], 3],
      [az['nav.item.returns'], 1],
      [az['nav.item.goodsReceipt'], 2],
      [az['nav.item.transfer'], 1],
    ] as const)
      expect(beforeClosing(`${name} (${n})`)()).toBeTruthy()
    expect(await within(page()).findByRole('button', { name: 'Jurnala yazılmayan əməliyyatlar: 1' })).toBeTruthy()
  })

  /* A closed month keeps drafts that can no longer be posted with their date (ERPCO-1072, ERPCO-1073). */
  const remedy = (date: string, ...kinds: ('invoice' | 'creditNote' | 'stock')[]) =>
    [
      az['monthEnd.closedDrafts'].replace('{date}', date),
      ...kinds.map((kind) => az[`monthEnd.closedDrafts.${kind}`]),
      az['monthEnd.closedDrafts.reopen'],
    ].join(' ')
  const closedSaid = () => page().querySelector('.month-end-closed')?.textContent
  const closedOn = async (closedUntil: string | null, run: () => Promise<void>) => {
    const calendar = ANSWERS['/api/identity/company/calendar']
    ANSWERS['/api/identity/company/calendar'] = { timeZone: 'Asia/Baku', today: '2026-12-23', closedUntil }
    try {
      await run()
    } finally {
      ANSWERS['/api/identity/company/calendar'] = calendar
    }
  }

  it('says what to do with each kind of draft of the closed days, in that month and in the month after it', async () => {
    await openMonthEnd()

    // December is open: it is not called a closed period, and only the earlier days are.
    const state = page().querySelector('.month-end-state')!.textContent
    expect(state).toContain('Bu ay açıqdır. 30.11.2026 daxil olmaqla əvvəlki günlər bağlıdır.')
    // November's drafts are still in December's lists: said here as well.
    await waitFor(() => expect(closedSaid()).toBe(remedy('30.11.2026', 'invoice', 'creditNote', 'stock')))
    expect(requests('/api/sales/invoices/drafts/count')).toContainEqual({ to: '2026-11-30' })

    fireEvent.click(screen.getByRole('button', { name: az['monthEnd.previous'] }))
    await waitFor(() => expect(closedSaid()).toBe(remedy('30.11.2026', 'invoice', 'creditNote', 'stock')))
  })

  it('counts a part-closed month only up to its closing day', async () => {
    // The sales drafts are dated after 05.12; a receipt and a transfer are not.
    noSalesDraftUpTo = '2026-12-05'
    await closedOn('2026-12-05', async () => {
      await openMonthEnd()
      await within(page()).findByText('Qaralama satış sənədləri: 4')
      await waitFor(() => expect(closedSaid()).toBe(remedy('05.12.2026', 'stock')))
    })
  })

  it('says nothing about closed drafts when nothing is closed', async () => {
    await closedOn(null, async () => {
      await openMonthEnd()
      await within(page()).findByText('Qaralama anbar sənədləri: 3')
      await within(page()).findByText('Qaralama satış sənədləri: 4')
      expect(closedSaid()).toBeUndefined()
    })
  })

  it('names only the kinds of draft that are there in a closed month', async () => {
    const usual = ANSWERS['/api/sales/invoices/drafts/count']
    ANSWERS['/api/sales/invoices/drafts/count'] = { count: 0 }
    draftReturns = 0
    try {
      await openMonthEnd()
      fireEvent.click(screen.getByRole('button', { name: az['monthEnd.previous'] }))
      await waitFor(() => expect(closedSaid()).toBe(remedy('30.11.2026', 'stock')))
    } finally {
      ANSWERS['/api/sales/invoices/drafts/count'] = usual
    }
  })

  it('counts the draft returns past the first page of their list', async () => {
    const usual = ANSWERS['/api/sales/invoices/drafts/count']
    ANSWERS['/api/sales/invoices/drafts/count'] = { count: 60 }
    draftReturns = 53
    try {
      await openMonthEnd()

      await within(page()).findByText('Qaralama satış sənədləri: 60')
      expect(beforeClosing(`${az['nav.item.salesDocuments']} (7)`)()).toBeTruthy()
      expect(beforeClosing(`${az['nav.item.returns']} (53)`)()).toBeTruthy()
    } finally {
      ANSWERS['/api/sales/invoices/drafts/count'] = usual
    }
  })

  describe('the money to look at before closing (decision 222)', () => {
    const usual = ANSWERS['/api/payments/month-end'] as object
    afterEach(() => {
      ANSWERS['/api/payments/month-end'] = usual
    })
    const counted = (id: number, expected: string, difference: string, reason: string | null = null) => ({
      id: `c-${id}`,
      warehouseId: 'w-1',
      warehouseName: 'Gənclik',
      date: '2026-12-20',
      counted: '0.00',
      expected,
      difference,
      reason,
    })
    const plain = (node: Element) => node.textContent?.replace(/\s/g, ' ') ?? ''

    it('names the tills below zero and the counts that differ, and leads to them from the headline', async () => {
      ANSWERS['/api/payments/month-end'] = {
        ...usual,
        tillsBelowZero: [{ warehouseId: 'w-1', warehouseName: 'Gənclik', balance: '-255.00' }],
        counts: {
          total: 8,
          differing: [
            counted(1, '-255.00', '255.00', 'sahibkarın pulu yazılmamışdı'),
            counted(2, '100.00', '-100.00'),
            ...[3, 4, 5, 6].map((id) => counted(id, '10.00', '1.00')),
          ],
        },
      }
      await openMonthEnd()

      // The month is not over on the company's 23.12: the tills are told as of that day.
      const tills = (await within(page()).findByText(/23\.12\.2026 tarixinə sıfırdan aşağı kassa: 1/)).closest('li')!
      expect(plain(tills)).toMatch(/Gənclik.*255,00/)
      expect(within(tills).getByRole('button', { name: az['monthEnd.tills.open'] })).toBeTruthy()

      const counts = within(page()).getByText(/Fərqli kassa sayımı: 6/).closest('li')!
      const rows = () => Array.from(counts.querySelectorAll('li'), plain)
      expect(rows()).toHaveLength(5)
      expect(rows()[0]).toContain('sahibkarın pulu yazılmamışdı')
      expect(rows()[0]).toContain(`${az['tillCount.unrecorded']} 255,00`)
      expect(rows()[1]).toContain(az['tillCount.noReason'])
      expect(rows()[1]).toContain(`${az['tillCount.short']} 100,00`)
      expect(rows()[2]).toContain(`${az['tillCount.over']} 1,00`)
      fireEvent.click(within(counts).getByRole('button', { name: 'Hamısını göstər (6)' }))
      expect(rows()).toHaveLength(6)

      fireEvent.click(within(page()).getByRole('button', { name: 'bağlamazdan əvvəl baxın: 7' }))
      expect(document.activeElement?.textContent).toBe(az['monthEnd.beforeClosing'])
    })

    it('says that no till is below zero and whether the month was counted', async () => {
      await openMonthEnd()
      expect(await within(page()).findByText(az['monthEnd.counts.none'])).toBeTruthy()
      expect(within(page()).getByText(az['monthEnd.tills.none'], { exact: false })).toBeTruthy()
      expect(within(page()).queryByRole('button', { name: /bağlamazdan əvvəl baxın/ })).toBeNull()

      cleanup()
      resetSessionHold()
      localStorage.clear()
      sessionStorage.clear()
      ANSWERS['/api/payments/month-end'] = { ...usual, counts: { total: 26, differing: [] } }
      await openMonthEnd()
      expect(await within(page()).findByText(/Kassa sayımlarında fərq yoxdur \(sayım: 26\)/)).toBeTruthy()
    })

    it('opens the tills afresh from the line about a till below zero, not where the window was left', async () => {
      ANSWERS['/api/payments/month-end'] = {
        ...usual,
        tillsBelowZero: [{ warehouseId: 'w-1', warehouseName: 'Gənclik', balance: '-255.00' }],
      }
      await openMonthEnd()
      fireEvent.click(screen.getByRole('button', { name: az['monthEnd.previous'] }))
      await screen.findByText(az['monthEnd.byDocuments'], { selector: 'th' })
      // Leaves a tills window open on last month.
      fireEvent.click(within(row(5)).getByRole('button', { name: az['monthEnd.moves'] }))
      await waitFor(() => expect(requests('/api/payments/transfers').length).toBeGreaterThan(0))

      fireEvent.click(screen.getAllByRole('button', { name: az['nav.section.reports'] })[0])
      fireEvent.click(screen.getAllByRole('button', { name: az['nav.item.monthEnd'] })[0])
      fireEvent.click(within(page()).getByRole('button', { name: az['monthEnd.next'] }))
      asked = []
      fireEvent.click(await within(page()).findByRole('button', { name: az['monthEnd.tills.open'] }))

      await waitFor(() => expect(requests('/api/payments/transfers').length).toBeGreaterThan(0))
      expect(requests('/api/payments/transfers')[0]).toMatchObject({ from: '2026-12-01', to: '2026-12-31' })
    })
  })

  it('leaves a figure the member may not read as a dash, never a match', async () => {
    account.permissions = ['ledger.read']
    await openMonthEnd()

    // Without the right to the money it is not even asked for.
    expect(requests('/api/payments/month-end')).toEqual([])
    for (const number of [5, 6, 7]) expect(cells(number)[5]).toBe('—')
    expect(within(page()).getByText(/3 tutuşdurulmayıb/)).toBeTruthy()
    expect(within(page()).queryByText(/hamısı uyğundur/)).toBeNull()
    expect(within(page()).getByText(az['monthEnd.withheld'])).toBeTruthy()
    // A link to a screen the member does not have is plain words.
    expect(within(row(1)).queryByRole('button', { name: /Anbarın dəyəri/ })).toBeNull()
    expect(within(row(1)).getByRole('button', { name: '205 hesabı, son qalıq' })).toBeTruthy()
  })

  it('asks for the money checks only with the ledger right too, as the server does', async () => {
    // The menu shows the page only with ledger.read, so the screen itself is drawn here.
    account.permissions = ['payments.read', 'payments.out']
    render(
      <LocaleProvider initialLocale="az" initialMessages={{ ...en, ...az }} storage={memoryStorage()}>
        <MonthEnd onOpen={() => {}} />
      </LocaleProvider>,
    )
    await waitFor(() => expect(cells(1)[2]).toBe('1 500,00'))

    expect(requests('/api/payments/month-end')).toEqual([])
    for (const number of [5, 6, 7]) expect(cells(number)[5]).toBe('—')
    expect(within(page()).getByText(az['monthEnd.withheld'])).toBeTruthy()
  })

  it('opens the tills on this month again after last month was looked at', async () => {
    await openMonthEnd()
    fireEvent.click(screen.getByRole('button', { name: az['monthEnd.previous'] }))
    await screen.findByText(az['monthEnd.byDocuments'], { selector: 'th' })
    fireEvent.click(within(row(5)).getByRole('button', { name: az['monthEnd.moves'] }))
    await waitFor(() => expect(requests('/api/payments/transfers').length).toBeGreaterThan(0))

    // Back to the month end window, which kept November, and on to December.
    fireEvent.click(screen.getAllByRole('button', { name: az['nav.section.reports'] })[0])
    fireEvent.click(screen.getAllByRole('button', { name: az['nav.item.monthEnd'] })[0])
    fireEvent.click(within(page()).getByRole('button', { name: az['monthEnd.next'] }))
    await screen.findByText(az['monthEnd.byDocuments'], { selector: 'th' })
    asked = []
    fireEvent.click(within(row(5)).getByRole('button', { name: az['monthEnd.moves'] }))

    await waitFor(() => expect(requests('/api/payments/transfers').length).toBeGreaterThan(0))
    expect(requests('/api/payments/transfers')[0]).toMatchObject({ from: '2026-12-01', to: '2026-12-31' })
  })

  it('asks for the whole stock, whatever warehouse and product the stock report kept', async () => {
    const key = 'erpcore.reports.stock.t-a.u-1'
    localStorage.setItem(key, JSON.stringify({ warehouseId: 'w-1', product: 'tea' }))
    await openMonthEnd()
    asked = []
    fireEvent.click(within(row(1)).getByRole('button', { name: /Anbarın dəyəri/ }))

    await waitFor(() => expect(requests('/api/reporting/stock').length).toBeGreaterThan(0))
    const sent = requests('/api/reporting/stock')[0]
    delete sent.groupBy
    delete sent.split
    delete sent.all
    delete sent.reconciliation
    expect(sent).toEqual({ asOf: '2026-12-31' })
    expect(localStorage.getItem(key)).toContain('tea')
  })

  it('links the sales line to one account when goods and services share it', async () => {
    await openMonthEnd()

    expect(within(row(3)).getAllByRole('button', { name: /hesabı/ }).map((button) => button.textContent)).toEqual([
      '601 hesabı, dövriyyə',
    ])
  })

  it('links the sales line to each account the revenue roles are mapped to', async () => {
    // The Polish chart keeps goods and services apart; a rate override of the template may add a third account.
    roles = roleList({ ...AZ_ROLES, revenue_goods: '730', revenue_services: '700', 'revenue_goods.0': '702' })
    await openMonthEnd()

    expect(within(row(3)).getAllByRole('button', { name: /hesabı/ }).map((button) => button.textContent)).toEqual([
      '700 hesabı, dövriyyə',
      '702 hesabı, dövriyyə',
      '730 hesabı, dövriyyə',
    ])
    asked = []
    fireEvent.click(within(row(3)).getByRole('button', { name: '730 hesabı, dövriyyə' }))
    await waitFor(() => expect(requests('/api/ledger/accounts/730/entries').length).toBeGreaterThan(0))
    expect(requests('/api/ledger/accounts/730/entries')[0]).toMatchObject({ from: '2026-12-01', to: '2026-12-31' })
  })

  it('links the VAT line to each account the output VAT roles are mapped to (ERPCO-1058)', async () => {
    // The German chart keeps the 7 % VAT in an account of its own, and the server adds both up.
    roles = roleList({ ...AZ_ROLES, vat_output: '1776', 'vat_output.19': '1776', 'vat_output.7': '1771' })
    await openMonthEnd()

    expect(within(row(4)).getAllByRole('button', { name: /hesabı/ }).map((button) => button.textContent)).toEqual([
      '1771 hesabı, dövriyyə',
      '1776 hesabı, dövriyyə',
    ])
    asked = []
    fireEvent.click(within(row(4)).getByRole('button', { name: '1771 hesabı, dövriyyə' }))
    await waitFor(() => expect(requests('/api/ledger/accounts/1771/entries').length).toBeGreaterThan(0))
    expect(requests('/api/ledger/accounts/1771/entries')[0]).toMatchObject({ from: '2026-12-01', to: '2026-12-31' })
  })

  it('names an unfinished stock count before closing and opens the unfinished ones (ERPCO-1049)', async () => {
    ANSWERS['/api/inventory/counts'] = [{ id: 'cn-1', status: 'draft', createdAt: '2026-11-30T10:00:00Z', lineCount: 1 }]
    try {
      await openMonthEnd()
      expect(await within(page()).findByText('Başa çatmamış inventarizasiya: 1')).toBeTruthy()
      // The month's own, and those of the closed days.
      expect(requests('/api/inventory/counts')).toHaveLength(2)
      expect(requests('/api/inventory/counts')).toContainEqual({ status: 'draft', to: '2026-12-31' })
      expect(requests('/api/inventory/counts')).toContainEqual({ status: 'draft', to: '2026-11-30' })

      fireEvent.click(screen.getByRole('button', { name: az['monthEnd.previous'] }))
      await screen.findByText(az['monthEnd.byDocuments'], { selector: 'th' })
      await within(page()).findByText('Başa çatmamış inventarizasiya: 1')
      asked = []
      fireEvent.click(
        within(page().querySelector<HTMLElement>('.month-end-todo')!).getByRole('button', { name: az['nav.item.stocktaking'] }),
      )

      // The journal's own read comes in pages.
      await waitFor(() => expect(requests('/api/inventory/counts').some((query) => query.limit)).toBe(true))
      expect(requests('/api/inventory/counts').find((query) => query.limit)).toMatchObject({ status: 'draft', to: '2026-11-30' })
    } finally {
      delete ANSWERS['/api/inventory/counts']
    }
  })

  const november = { from: '2026-11-01', to: '2026-11-30' }
  const inRow = (number: number, name: RegExp | string) => () => within(row(number)).getByRole('button', { name })
  /* The stock drafts of the month chosen (ERPCO-1048): counted by their day, and the link opens those alone. */
  it('counts the stock drafts up to the month chosen and opens just those', async () => {
    await openMonthEnd()
    fireEvent.click(screen.getByRole('button', { name: az['monthEnd.previous'] }))
    await within(page()).findByText('Qaralama anbar sənədləri: 1')

    asked = []
    fireEvent.click(beforeClosing(`${az['nav.item.goodsReceipt']} (1)`)())

    const state = await screen.findByLabelText<HTMLSelectElement>(az['journal.filter.status'])
    expect(state.value).toBe('draft')
    const rows = () => document.querySelectorAll('.window-pane:not([hidden]) tbody tr')
    await waitFor(() => expect(rows()).toHaveLength(1))
    expect(rows()[0].textContent).toContain('30.11.2026')
    // The warehouse section reads the transfers on the way for itself; the list asks for no posted document.
    expect(requests('/api/inventory/documents').filter((sent) => !sent.onTheWay)).toEqual([])
  })

  /* A filed sheet is told from another by its company, month and print time (ERPCO-1048). */
  it('puts the company, the month and the time of printing on the paper', async () => {
    await openMonthEnd()
    const head = () => page().querySelector<HTMLElement>('.page-print-head')!
    await waitFor(() => expect(head().textContent).toContain('Nümunə MMC · VÖEN: 1234567891'))
    expect(head().textContent).toContain(`${az['dashboard.month.12']} 2026`)

    vi.useFakeTimers({ toFake: ['Date'] })
    try {
      vi.setSystemTime(new Date('2027-01-05T06:00:00Z'))
      act(() => void window.dispatchEvent(new Event('beforeprint')))
      expect(head().textContent).toContain('05.01.2027')
    } finally {
      vi.useRealTimers()
    }
  })

  it.each([
    ['the stock value', inRow(1, /Anbarın dəyəri/), '/api/reporting/stock', { asOf: '2026-11-30' }],
    ['receivables', inRow(2, /Debitor borcları/), '/api/reporting/receivables', { asOf: '2026-11-30' }],
    ['the sales', inRow(3, /Satış, ƏDV-siz/), '/api/reporting/sales', november],
    ['the money on orders', inRow(7, /Müştərilərdən əvvəlcədən/), '/api/payments/advances/held', { date: '2026-11-30' }],
    ['the receipts', inRow(5, az['nav.item.paymentReceipts']), '/api/payments/payments', november],
    ['the expenses', inRow(5, az['nav.item.expenses']), '/api/payments/expenses', november],
    ['the supplier payments', inRow(6, az['nav.item.supplierPayments']), '/api/payments/supplier-payments', november],
    ['the transfers', inRow(5, az['monthEnd.moves']), '/api/payments/transfers', november],
    // A balance's link opens that month alone: the card carries what came before as its opening balance (ERPCO-1051).
    ['the stock balance', inRow(1, '205 hesabı, son qalıq'), '/api/ledger/accounts/205/entries', november],
    ['the receivables balance', inRow(2, '211 hesabı, son qalıq'), '/api/ledger/accounts/211/entries', november],
    ['the order money balance', inRow(7, '543 hesabı, son qalıq'), '/api/ledger/accounts/543/entries', november],
    ['a turnover', inRow(3, '601 hesabı, dövriyyə'), '/api/ledger/accounts/601/entries', november],
    ['the draft invoices', beforeClosing(new RegExp(`^${az['nav.item.salesDocuments']}`)), '/api/sales/invoices', { kind: 'invoice', status: 'draft', to: '2026-11-30' }],
    ['the draft returns', beforeClosing(new RegExp(`^${az['nav.item.returns']}`)), '/api/sales/invoices', { kind: 'credit_note', status: 'draft', to: '2026-11-30' }],
  ])('opens %s of the month chosen', async (_, button, path, query) => {
    await openMonthEnd()
    fireEvent.click(screen.getByRole('button', { name: az['monthEnd.previous'] }))
    await screen.findByText(az['monthEnd.byDocuments'], { selector: 'th' })

    // Opening the Reports section has already asked for its first report: only what the link asks for counts.
    asked = []
    following = true
    fireEvent.click(button())

    await waitFor(() => expect(requests(path).length).toBeGreaterThan(0))
    const sent = requests(path)[0]
    // How much to read and how to group it are the screen's own.
    delete sent.limit
    delete sent.groupBy
    delete sent.split
    delete sent.all
    delete sent.reconciliation
    expect(sent).toEqual(query)
  })
})
