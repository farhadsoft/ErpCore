import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { PaymentsJournal } from './RegisterJournals'

vi.setConfig({ testTimeout: 15_000 })

type User = { userId: string; tenantId: string; permissions: string[]; locationScope?: object }
const session = { user: {} as User }
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: session.user }) }))
const limited = vi.hoisted(() => ({ value: false }))
vi.mock('../auth/session', async (original) => ({
  ...(await original<typeof import('../auth/session')>()),
  isLimited: () => limited.value,
}))
const names = vi.hoisted(() => ({ value: {} as Record<string, string>, asked: [] as string[][] }))
vi.mock('../metadata/useRecordNames', async (original) => ({
  ...(await original<typeof import('../metadata/useRecordNames')>()),
  useRecordNames: (_entity: string, ids: string[]) => {
    names.asked.push(ids)
    return names.value
  },
}))

const TODAY = '2026-12-25'
const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
const zero = { in: '0.00', back: '0.00', undone: { count: 0, amount: '0.00' }, result: '0.00' }
const order = (n: number, amount: string) => ({
  orderId: `o-${n}`,
  number: `ZAM/2026/000${n}`,
  customerId: `c-${n}`,
  amount,
})
const HELD = { currency: 'AZN', total: '270.00', orders: [order(1, '255.00'), order(5, '15.00')], openingAdvances: [] as object[] }
const DAY = {
  currency: 'AZN',
  cash: zero,
  card: zero,
  bank: zero,
  people: [],
  rows: [] as object[],
  otherDate: [],
  paidFromAdvances: { total: '108.00', orders: [order(3, '180.00'), order(4, '-72.00')], openingAdvances: [] },
}
const advance = (extra: object = {}) => ({
  id: 'a-1',
  kind: 'advance',
  invoiceId: null,
  orderId: 'o-6',
  orderNumber: 'ZAM/2026/0006',
  customerId: 'c-6',
  warehouseId: null,
  method: 'card',
  amount: '200.00',
  currency: 'AZN',
  createdBy: 'u-me',
  reversesId: null,
  ...extra,
})

function api({ day = DAY as object, held = HELD as object, list = [] as object[], status = 200 } = {}) {
  const asked: string[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost')
      asked.push(url.pathname + url.search)
      const date = url.searchParams.get('date') ?? TODAY
      if (url.pathname === '/api/payments/advances/held')
        return status === 200 ? json({ ...held, date }) : json({ title: 'Forbidden' }, status)
      if (url.pathname === '/api/payments/day-totals') return json({ ...day, date })
      if (url.pathname === '/api/payments/payments') return json(list)
      return json([])
    }),
  )
  return { held: () => asked.filter((path) => path.startsWith('/api/payments/advances/held')), asked }
}

const openItem = vi.fn()
const show = (tab?: 'dayTotal.tab' | 'dayTotal.tabHeld') => {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <PaymentsJournal userId="u-me" openItem={openItem} />
    </IntlProvider>,
  )
  if (tab) fireEvent.click(screen.getByRole('tab', { name: az[tab] }))
}
const text = (element: Element) => element.textContent!.replace(/\u2212/g, '-').replace(/\u00a0/g, ' ')
const lines = (table: Element) =>
  Array.from(table.querySelectorAll('tbody tr, tfoot tr'), (line) => Array.from(line.children, text))
const held = () => screen.findByRole('table', { name: az['dayTotal.tabHeld'] })
const paid = () => screen.findByRole('table', { name: az['dayTotal.advances.title'] })

beforeEach(() => {
  session.user = { userId: 'u-me', tenantId: 't', permissions: ['payments.read', 'sales.read'] }
  limited.value = false
  names.value = { 'c-1': 'Demo Servis', 'c-3': 'Alıcı MMC', 'c-6': 'Tikinti MMC' }
  names.asked = []
  openItem.mockClear()
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('money on orders', () => {
  it("lists the orders with the server's total, and a dash where the customer may not be read", async () => {
    const server = api()
    show('dayTotal.tabHeld')

    expect(lines(await held())).toEqual([
      ['ZAM/2026/0001', 'Demo Servis', '255,00 ₼'],
      ['ZAM/2026/0005', '—', '15,00 ₼'],
      ['Cəmi', '270,00 ₼'],
    ])
    expect(server.held()).toEqual(['/api/payments/advances/held'])
    expect(screen.getByLabelText<HTMLInputElement>(az['journal.column.date']).value).toBe(TODAY)
    expect(screen.queryByText(az['held.ownShops'])).toBeNull()
  })

  it('lists the advances from the old program after the orders, also on their own', async () => {
    const openingAdvances = [
      { id: 'a-1', number: 'AV-17', customerId: 'c-3', amount: '30.00' },
      { id: 'a-2', number: 'Köhnə avans', customerId: 'c-9', amount: '20.00' },
    ]
    const old = [
      [`AV-17 ${az['held.oldAdvance']}`, 'Alıcı MMC', '30,00 ₼'],
      [`Köhnə avans ${az['held.oldAdvance']}`, '—', '20,00 ₼'],
    ]
    api({ held: { ...HELD, total: '320.00', openingAdvances } })
    show('dayTotal.tabHeld')
    const table = await held()
    expect(lines(table).slice(2)).toEqual([...old, ['Cəmi', '320,00 ₼']])
    // An old advance belongs to no order, so there is nothing to open.
    expect(within(table).queryByRole('button', { name: /AV-17/ })).toBeNull()
    cleanup()

    api({ held: { currency: 'AZN', total: '50.00', orders: [], openingAdvances } })
    show('dayTotal.tabHeld')
    expect(lines(await held())).toEqual([...old, ['Cəmi', '50,00 ₼']])
  })

  it('asks for another day and keeps it over a look at the entries', async () => {
    const server = api()
    show('dayTotal.tabHeld')
    await held()
    fireEvent.click(screen.getByRole('button', { name: az['dayTotal.previous'] }))
    await waitFor(() => expect(server.held().at(-1)).toBe('/api/payments/advances/held?date=2026-12-24'))

    fireEvent.click(screen.getByRole('tab', { name: az['dayTotal.tabEntries'] }))
    fireEvent.click(screen.getByRole('tab', { name: az['dayTotal.tabHeld'] }))
    await held()
    expect(screen.getByLabelText<HTMLInputElement>(az['journal.column.date']).value).toBe('2026-12-24')
  })

  it('opens an order from its number', async () => {
    api()
    show('dayTotal.tabHeld')
    fireEvent.click(within(await held()).getByRole('button', { name: 'ZAM/2026/0005' }))
    expect(openItem).toHaveBeenCalledWith('sales', 'sales.orders', 'o-5')
  })

  it('shows the number as text to a member who may not read orders', async () => {
    session.user.permissions = ['payments.read']
    api()
    show('dayTotal.tabHeld')
    expect(within(await held()).queryAllByRole('button')).toEqual([])
    expect(lines(await held())[0][0]).toBe('ZAM/2026/0001')
  })

  it('stays for a member limited to some shops and says whose orders these are', async () => {
    limited.value = true
    api()
    show('dayTotal.tabHeld')
    await held()
    expect(screen.getByText(az['held.ownShops'])).toBeTruthy()
  })

  it('says that no order holds money, without a table', async () => {
    api({ held: { currency: 'AZN', total: '0.00', orders: [], openingAdvances: [] } })
    show('dayTotal.tabHeld')
    await screen.findByText(az['held.empty'])
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('says there is no access to a member who may not read money', async () => {
    api({ status: 403 })
    show('dayTotal.tabHeld')
    await screen.findByText(az['journal.forbidden'])
    expect(screen.queryByLabelText(az['journal.column.date'])).toBeNull()
  })
})

describe('advances in the day total and the entries', () => {
  it('shows what invoices used of the advances apart from the totals, also on a day without money', async () => {
    api()
    show('dayTotal.tab')
    expect(lines(await paid())).toEqual([
      ['ZAM/2026/0003', 'Alıcı MMC', '180,00 ₼'],
      ['ZAM/2026/0004', '—', '-72,00 ₼'],
      ['Cəmi', '108,00 ₼'],
    ])
    expect(screen.getByText(az['dayTotal.advances.note'])).toBeTruthy()
    expect(screen.getByText(az['dayTotal.empty'])).toBeTruthy()
    expect(lines(document.querySelector('.day-figures')!).at(-1)).toEqual(['Cəmi', '0,00 ₼', '0,00 ₼', '0,00 ₼', '0,00 ₼'])
    fireEvent.click(screen.getByRole('button', { name: 'ZAM/2026/0003' }))
    expect(openItem).toHaveBeenCalledWith('sales', 'sales.orders', 'o-3')
  })

  it('lists the old advances used that day after the orders, also when no order was', async () => {
    const old = { id: 'v-1', number: 'AV-17', customerId: 'c-3', amount: '50.00' }
    api({ day: { ...DAY, paidFromAdvances: { total: '50.00', orders: [], openingAdvances: [old] } } })
    show('dayTotal.tab')
    const shown = lines(await paid())
    expect(shown.map((line) => [line[0], line.at(-1)])).toEqual([
      [`AV-17 ${az['held.oldAdvance']}`, '50,00 ₼'],
      ['Cəmi', '50,00 ₼'],
    ])
  })

  it('has no such table on a day when no advance was used', async () => {
    api({ day: { ...DAY, paidFromAdvances: { total: '0.00', orders: [], openingAdvances: [] } } })
    show('dayTotal.tab')
    await screen.findByText(az['dayTotal.empty'])
    expect(screen.queryByText(az['dayTotal.advances.title'])).toBeNull()
  })

  it("names the order and its customer on the rows of the day, and reads no invoice for them", async () => {
    const rows = [
      advance({ date: TODAY, createdAt: '2026-12-25T09:12:00' }),
      advance({ id: 'a-2', kind: 'advance_refund', amount: '-40.00', customerId: 'c-7', date: TODAY, createdAt: '2026-12-25T13:15:00' }),
    ]
    const server = api({ day: { ...DAY, rows } })
    show('dayTotal.tab')
    const table = await screen.findByRole('table', { name: /tarixli yazılışlar/ })
    expect(lines(table).map((line) => line.slice(1, 4))).toEqual([
      [az['journal.entry.advance'], 'Sifariş ZAM/2026/0006', 'Tikinti MMC'],
      [az['journal.entry.refund'], 'Sifariş ZAM/2026/0006', '—'],
    ])
    expect(server.asked.filter((path) => path.startsWith('/api/sales/invoices'))).toEqual([])
  })

  it('names the old advance and its customer on money given back from it, without asking the catalog', async () => {
    const back = advance({
      id: 'b-1',
      kind: 'advance_refund',
      amount: '-40.00',
      orderId: null,
      orderNumber: null,
      openingAdvanceId: 'oa-1',
      oldNumber: 'AV-17',
      customerName: 'Sahil Market',
      paymentDate: TODAY,
      date: TODAY,
      createdAt: '2026-12-25T13:15:00',
    })
    const named = az['journal.oldAdvance'].replace('{number}', 'AV-17')
    const server = api({ list: [back], day: { ...DAY, rows: [back] } })
    show()
    await screen.findByText(named)
    expect(lines(document.querySelector('table')!)[0].slice(1, 4)).toEqual([named, 'Sahil Market', az['journal.entry.refund']])
    fireEvent.click(screen.getByRole('tab', { name: az['dayTotal.tab'] }))
    const table = await screen.findByRole('table', { name: /tarixli yazılışlar/ })
    expect(lines(table)[0].slice(1, 4)).toEqual([az['journal.entry.refund'], named, 'Sahil Market'])
    expect(names.asked.flat()).not.toContain('c-6')
    expect(server.asked.filter((path) => path.startsWith('/api/sales/invoices'))).toEqual([])
  })

  it('names the order, the customer and the kind in the entries, and a dash for an order without a number', async () => {
    const date = { paymentDate: TODAY }
    api({ list: [advance(date), advance({ ...date, id: 'a-2', kind: 'advance_refund', orderNumber: null, amount: '-40.00' })] })
    show()
    await screen.findByText('Sifariş ZAM/2026/0006')
    const cells = lines(document.querySelector('table')!).slice(0, 2)
    expect(cells.map((line) => line.slice(1, 4))).toEqual([
      ['Sifariş ZAM/2026/0006', 'Tikinti MMC', az['journal.entry.advance']],
      ['—', 'Tikinti MMC', az['journal.entry.refund']],
    ])
  })
})
