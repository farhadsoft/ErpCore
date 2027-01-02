import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { PaymentsJournal } from './RegisterJournals'

vi.setConfig({ testTimeout: 15_000 })

const session = vi.hoisted(() => ({
  user: { userId: 'u-me', permissions: ['payments.read'] } as { userId: string; permissions: string[]; restrictLocations?: boolean; warehouseIds?: string[] },
}))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: session.user }) }))

const TODAY = '2026-12-22'
const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const figures = (into = '0.00', back = '0.00', undone = '0.00', count = 0, result = '0.00') => ({
  in: into,
  back,
  undone: { count, amount: undone },
  result,
})
const nothing = { cash: figures(), card: figures(), bank: figures() }

const row = (id: string, extra: object = {}) => ({
  id,
  kind: 'payment',
  invoiceId: 'i-1',
  warehouseId: 'w-1',
  date: TODAY,
  method: 'cash',
  amount: '120.00',
  createdAt: '2026-12-22T09:14:00',
  createdBy: 'u-me',
  reversesId: null,
  ...extra,
})

const DAY = {
  currency: 'AZN',
  cash: figures('615.00', '59.00', '-450.00', 1, '106.00'),
  card: figures('416.00', '50.00', '0.00', 0, '366.00'),
  bank: figures('354.00', '0.00', '0.00', 0, '354.00'),
  people: [
    {
      createdBy: 'u-me',
      warehouseId: 'w-1',
      cash: figures('120.00', '59.00', '0.00', 0, '61.00'),
      card: figures('236.00', '0.00', '0.00', 0, '236.00'),
      bank: figures(),
    },
    // Money taken and undone the same day: the method moved, though nothing is left of it.
    { createdBy: 'u-other', warehouseId: 'w-2', ...nothing, cash: figures('0.00', '0.00', '-450.00', 1, '-450.00') },
    // Two undos that cancel out: still a method this person worked with.
    { createdBy: null, warehouseId: null, ...nothing, bank: figures('0.00', '0.00', '0.00', 2, '0.00') },
  ],
  rows: [
    row('p-1'),
    row('p-2', { amount: '450.00', createdBy: 'u-other', warehouseId: 'w-2' }),
    row('p-3', { kind: 'payment_undo', amount: '-450.00', createdBy: 'u-other', warehouseId: 'w-2', reversesId: 'p-2' }),
    row('r-1', { kind: 'refund', amount: '-59.00', createdBy: null, warehouseId: null }),
  ],
  otherDate: [row('p-9', { date: '2026-12-19', method: 'bank', amount: '236.00' })],
  paidFromAdvances: { total: '0.00', orders: [], openingAdvances: [] },
}

const LISTED = [
  { id: 'p-2', reversedById: 'p-3' },
  { id: 'p-3', reversesId: 'p-2', reason: 'Səhv məbləğ' },
]

/** What is in each till: the shop's, a second one's, and cash recorded for no shop (never any here). */
const BALANCES = {
  currency: 'AZN',
  total: '1637.00',
  bookBalance: '1637.00',
  rows: [
    { warehouseId: 'w-1', name: 'Gənclik', active: true, startDate: null, balance: '1637.00', hasMoney: true },
    { warehouseId: 'w-2', name: 'Nizami', active: true, startDate: '2026-12-01', balance: '0.00', hasMoney: false },
    { warehouseId: null, name: null, active: true, startDate: null, balance: '0.00', hasMoney: false },
  ],
}

const IN_TILL = {
  date: TODAY,
  start: '1345.20',
  sales: '354.00',
  returned: '47.20',
  advancesIn: '0.00',
  advancesBack: '0.00',
  expenses: '15.00',
  supplierPayments: '0.00',
  transfers: '0.00',
  ownerMoney: '0.00',
  now: '1637.00',
  waiting: { count: 0, amount: '0.00' },
  currency: 'AZN',
}

type Options = { day?: object; status?: number; tills?: boolean; names?: boolean; marks?: boolean; oneWarehouse?: boolean; noWarehouses?: boolean }

function api({ day = DAY, status = 200, tills = true, names = true, marks = true, oneWarehouse, noWarehouses }: Options = {}) {
  const asked: string[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost')
      asked.push(url.pathname + url.search)
      if (url.pathname === '/api/payments/day-totals') {
        if (status !== 200) return json({ title: 'Forbidden' }, status)
        const of = url.searchParams.get('warehouseId')
        const { rows } = day as { rows?: { warehouseId: string | null }[] }
        return json({
          ...day,
          ...(of && rows && { rows: rows.filter((entry) => entry.warehouseId === of) }),
          date: url.searchParams.get('date') ?? TODAY,
        })
      }
      if (url.pathname === '/api/payments/day-totals/unpaid') return json({ date: TODAY, totals: [], invoices: [] })
      if (url.pathname === '/api/payments/payments') return marks ? json(url.searchParams.has('from') ? LISTED : []) : json({}, 500)
      if (url.pathname === '/api/inventory/warehouses')
        return tills
          ? json(
              [
                { id: 'w-1', name: 'Gənclik', isActive: true },
                { id: 'w-2', name: 'Nizami', isActive: false },
              ].slice(0, noWarehouses ? 0 : oneWarehouse ? 1 : 2),
            )
          : json({ title: 'Forbidden' }, 403)
      if (url.pathname === '/api/payments/tills') return json(BALANCES)
      if (url.pathname === '/api/payments/day-totals/till') return json(IN_TILL)
      if (url.pathname === '/api/identity/members/names')
        return names ? json([{ userId: 'u-other', email: 'orxan@demo.example.com' }]) : json({ title: 'Forbidden' }, 403)
      if (url.pathname === '/api/sales/invoices/i-1') return json({ id: 'i-1', number: 'FV/1', buyerName: 'Alıcı MMC' })
      return json({ today: TODAY })
    }),
  )
  return { asked, days: () => asked.filter((path) => /^\/api\/payments\/day-totals(\?|$)/.test(path)) }
}

function open() {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <PaymentsJournal userId="u-me" />
    </IntlProvider>,
  )
  fireEvent.click(screen.getByRole('tab', { name: az['dayTotal.tab'] }))
}

const text = (element: Element) => element.textContent!.replace(/\u2212/g, '-').replace(/\u00a0/g, ' ')
const cells = (line: Element) => Array.from(line.children, text)
const lines = (table: Element) => Array.from(table.querySelectorAll('tbody tr, tfoot tr'), cells)
const tables = () => Array.from(document.querySelectorAll('table'))
const rowsOf = (name: RegExp) => lines(screen.getByRole('table', { name }))
const DATED = /tarixli yazılışlar/
const OTHER = /qeydə alınıb, başqa tarix/
const button = (name: string) => screen.getByRole('button', { name })
const dateBox = () => screen.getByLabelText<HTMLInputElement>(az['journal.column.date'])
const tillBox = () => screen.getByLabelText<HTMLSelectElement>(az['payment.till'])
const shown = () => screen.findByRole('table', { name: DATED })

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  localStorage.clear()
  session.user = { userId: 'u-me', permissions: ['payments.read'] }
})

const closesTheTill = () => (session.user = { userId: 'u-me', permissions: ['payments.read', 'payments.out'] })
const onAPhone = () =>
  vi.stubGlobal('matchMedia', () => ({ matches: true, addEventListener: () => {}, removeEventListener: () => {} }))
const inTill = () => screen.findByRole('heading', { name: az['dayTotal.inTill'] })
const folded = () => document.querySelector<HTMLDetailsElement>('details.day-money')

describe('the heading of the day total window', () => {
  // GH #1636: the heading says what is under it, whichever tab the window opened on.
  it('follows the tab', async () => {
    api()
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <PaymentsJournal userId="u-me" dayTotal />
      </IntlProvider>,
    )
    const heading = () => screen.getByRole('heading', { level: 2 }).textContent

    expect(heading()).toBe(az['dayTotal.tab'])
    fireEvent.click(screen.getByRole('tab', { name: az['dayTotal.tabEntries'] }))
    expect(heading()).toBe(az['nav.item.paymentReceipts'])
    fireEvent.click(screen.getByRole('tab', { name: az['dayTotal.tab'] }))
    expect(heading()).toBe(az['dayTotal.tab'])
  })
})

describe('day total', () => {
  it('shows each method with its undos, and adds only the total line', async () => {
    const server = api()
    open()
    await shown()

    // No date in the first request: the server's answer is the company's today.
    expect(server.days()).toEqual(['/api/payments/day-totals'])
    expect(dateBox().value).toBe(TODAY)
    expect(lines(tables()[0])).toEqual([
      ['Nağd', '615,00 ₼', '59,00 ₼', '-450,00 ₼', '106,00 ₼'],
      ['Kart', '416,00 ₼', '50,00 ₼', '0,00 ₼', '366,00 ₼'],
      ['Bank', '354,00 ₼', '0,00 ₼', '0,00 ₼', '354,00 ₼'],
      ['Cəmi', '1 385,00 ₼', '109,00 ₼', '-450,00 ₼', '826,00 ₼'],
    ])
    expect(screen.getByText(az['dayTotal.allTills'])).toBeTruthy()
    expect(screen.getByText(az['dayTotal.note'], { exact: false })).toBeTruthy()
  })

  it('splits the money by person and till, with a total where a person used more than one method', async () => {
    api()
    open()
    await shown()
    await screen.findAllByRole('cell', { name: 'Nizami' })

    await waitFor(() =>
      expect(lines(tables()[1])).toEqual([
        ['Siz', 'Gənclik', 'Nağd', '120,00 ₼', '59,00 ₼', '0,00 ₼', '61,00 ₼'],
        ['Kart', '236,00 ₼', '0,00 ₼', '0,00 ₼', '236,00 ₼'],
        ['Cəmi', '356,00 ₼', '59,00 ₼', '0,00 ₼', '297,00 ₼'],
        ['orxan@demo.example.com', 'Nizami', 'Nağd', '0,00 ₼', '0,00 ₼', '-450,00 ₼', '-450,00 ₼'],
        ['—', '—', 'Bank', '0,00 ₼', '0,00 ₼', '0,00 ₼', '0,00 ₼'],
      ]),
    )
  })

  it('lists the rows of the date with the reason of an undo, and apart those entered for another date', async () => {
    const server = api()
    open()
    await shown()
    await screen.findAllByText('FV/1')
    await screen.findAllByText('orxan@demo.example.com', { selector: 'td' })

    expect(rowsOf(DATED)).toEqual([
      ['09:14', 'Ödəniş', 'FV/1', 'Alıcı MMC', 'Gənclik', 'Nağd', '120,00 ₼', 'Siz'],
      ['09:14', `Ödəniş${az['journal.entry.reversed']}`, 'FV/1', 'Alıcı MMC', 'Nizami', 'Nağd', '450,00 ₼', 'orxan@demo.example.com'],
      ['09:14', `${az['journal.entry.reversal']}Səhv məbləğ`, 'FV/1', 'Alıcı MMC', 'Nizami', 'Nağd', '-450,00 ₼', 'orxan@demo.example.com'],
      ['09:14', az['journal.entry.refund'], 'FV/1', 'Alıcı MMC', '—', 'Nağd', '-59,00 ₼', '—'],
    ])
    expect(rowsOf(OTHER)).toEqual([
      ['09:14', `19.12.2026${az['dayTotal.otherDate']}`, 'Ödəniş', 'FV/1', 'Alıcı MMC', 'Gənclik', 'Bank', '236,00 ₼', 'Siz'],
    ])
    expect(server.asked).toContain(`/api/payments/payments?from=${TODAY}&to=${TODAY}`)
  })

  it('keeps the rows readable without names, tills or the payment list', async () => {
    api({ names: false, tills: false, marks: false })
    open()
    await shown()
    await screen.findAllByText('FV/1')

    expect(screen.queryByLabelText(az['payment.till'])).toBeNull()
    expect(rowsOf(DATED).map((line) => [line[1], line[4], line[7]])).toEqual([
      ['Ödəniş', '—', 'Siz'],
      ['Ödəniş', '—', '—'],
      [az['journal.entry.reversal'], '—', '—'],
      [az['journal.entry.refund'], '—', '—'],
    ])
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('asks for one till, and then neither names it on every row nor says all are shown', async () => {
    const server = api()
    open()
    await shown()
    await waitFor(() => expect(tillBox().options).toHaveLength(3))

    fireEvent.change(tillBox(), { target: { value: 'w-2' } })
    await waitFor(() => expect(server.days().at(-1)).toBe('/api/payments/day-totals?warehouseId=w-2'))
    await shown()
    expect(screen.queryByText(az['dayTotal.allTills'])).toBeNull()
    const headings = within(screen.getByRole('table', { name: DATED })).getAllByRole('columnheader')
    expect(headings.map(text)).not.toContain(az['payment.till'])
  })

  it('moves a day back and forth, returns to today, and waits for a whole date', async () => {
    const server = api()
    open()
    await shown()

    fireEvent.click(button(az['dayTotal.previous']))
    await waitFor(() => expect(server.days().at(-1)).toBe('/api/payments/day-totals?date=2026-12-21'))
    fireEvent.click(button(az['dayTotal.next']))
    await waitFor(() => expect(server.days().at(-1)).toBe(`/api/payments/day-totals?date=${TODAY}`))

    fireEvent.change(dateBox(), { target: { value: '0002-03-01' } })
    expect(dateBox().value).toBe('0002-03-01')
    expect(server.days()).toHaveLength(3)

    fireEvent.change(dateBox(), { target: { value: '2027-01-01' } })
    await waitFor(() => expect(server.days().at(-1)).toBe('/api/payments/day-totals?date=2027-01-01'))
    await shown()
    fireEvent.click(button(az['dayTotal.previous']))
    await waitFor(() => expect(server.days().at(-1)).toBe('/api/payments/day-totals?date=2026-12-31'))

    fireEvent.click(button(az['dayTotal.today']))
    await waitFor(() => expect(server.days().at(-1)).toBe('/api/payments/day-totals'))
  })

  it.each([
    ['is still loading', () => new Promise<Response>(() => {})],
    ['failed to load', () => Promise.resolve(json({ title: 'Broken' }, 500))],
  ])('does not say "today" over a past date that %s', async (_, answer) => {
    api()
    const served = globalThis.fetch
    vi.stubGlobal(
      'fetch',
      vi.fn((input: RequestInfo | URL, init?: RequestInit) => (String(input).includes('date=2026-12-21') ? answer() : served(input, init))),
    )
    open()
    await shown()

    fireEvent.click(button(az['dayTotal.previous']))

    await waitFor(() => expect(screen.queryByRole('table', { name: DATED })).toBeNull())
    expect(screen.queryByRole('heading', { name: az['dayTotal.money.today'] })).toBeNull()
    expect(screen.getByRole('heading', { name: az['dayTotal.money.date'].replace('{date}', '21.12.2026') })).toBeTruthy()
  })

  it('keeps the chosen date over a look at the entries', async () => {
    const server = api()
    open()
    await shown()
    fireEvent.click(button(az['dayTotal.previous']))
    await shown()

    fireEvent.click(screen.getByRole('tab', { name: az['dayTotal.tabEntries'] }))
    expect(screen.queryByRole('table', { name: DATED })).toBeNull()
    fireEvent.click(screen.getByRole('tab', { name: az['dayTotal.tab'] }))
    await shown()
    expect(dateBox().value).toBe('2026-12-21')
    expect(server.days().at(-1)).toBe('/api/payments/day-totals?date=2026-12-21')
  })

  it('says a day has no entries, with every figure zero', async () => {
    const server = api({ day: { currency: 'AZN', ...nothing, people: [], rows: [], otherDate: [], paidFromAdvances: DAY.paidFromAdvances } })
    open()

    await screen.findByText(az['dayTotal.empty'])
    expect(tables()).toHaveLength(1)
    expect(lines(tables()[0]).at(-1)).toEqual(['Cəmi', '0,00 ₼', '0,00 ₼', '0,00 ₼', '0,00 ₼'])
    expect(server.asked.filter((path) => path.startsWith('/api/payments/payments?from='))).toEqual([])
  })

  it('says there is no access, and shows no filter, to a member who may not read money', async () => {
    api({ status: 403 })
    open()

    await screen.findByText(az['journal.forbidden'])
    expect(tables()).toHaveLength(0)
    expect(screen.queryByLabelText(az['journal.column.date'])).toBeNull()
  })

  it('shows a long day a page at a time', async () => {
    const many = Array.from({ length: 51 }, (_, index) => row(`p-${index}`, { amount: `${index + 1}.00` }))
    api({ day: { ...DAY, rows: many, otherDate: [] } })
    open()
    await shown()
    expect(rowsOf(DATED)).toHaveLength(50)

    fireEvent.click(button(az['records.pager.next']))
    expect(rowsOf(DATED).map((line) => line[6])).toEqual(['51,00 ₼'])
  })
})

// jsdom applies no media query, so the two things a phone needs are read from the markup and the stylesheet.
describe('day total on a phone', () => {
  it('captions the four figures under their own attribute, so the journal card rules leave their layout alone', async () => {
    api()
    open()
    await shown()

    expect(document.querySelectorAll('.day-figures td[data-label]')).toHaveLength(0)
    expect(tables()[0].querySelector('td[data-figure="in"]')!.getAttribute('data-caption')).toBe(az['dayTotal.moneyIn'])
  })

  it('gives the date and the till a full row each, so the date box is not squeezed away', () => {
    // Through a variable: the bundler rewrites a literal here into an asset address.
    const path = '../styles/phone.css'
    const phone = readFileSync(fileURLToPath(new URL(path, import.meta.url)), 'utf8')
    expect(phone).toMatch(/\.journal-filters\.day-filters\s*\{\s*grid-template-columns: minmax\(0, 1fr\);/)
  })
})

describe('the day total opens on the drawer (ERPCO-940)', () => {
  it('is of the only warehouse, without asking which till', async () => {
    closesTheTill()
    const server = api({ oneWarehouse: true })
    open()

    await inTill()
    expect(server.asked.some((path) => path.startsWith('/api/payments/day-totals/till?warehouseId=w-1'))).toBe(true)
    expect(screen.queryByRole('combobox')).toBeNull()
    expect(await screen.findByText(az['till.notStarted'])).toBeTruthy()
    // A wide screen keeps the money open under its heading.
    expect(screen.getByRole('heading', { name: az['dayTotal.money.today'] })).toBeTruthy()
    expect(folded()).toBeNull()
  })

  // A bank payment of an old debt, or on an invoice that names no warehouse, is recorded with none.
  it('keeps the money recorded with no warehouse in sight where there is only one', async () => {
    const bank = row('p-bank', { method: 'bank', amount: '354.00', warehouseId: null })
    const server = api({ oneWarehouse: true, day: { ...DAY, rows: [bank], otherDate: [] } })
    open()

    const entries = await shown()
    expect(text(entries)).toContain('354,00 ₼')
    expect(server.days().at(-1)).toBe('/api/payments/day-totals')
    expect(screen.queryByText(az['dayTotal.allTills'])).toBeNull()
  })

  it('names the warehouse for a member limited to it', async () => {
    session.user = { userId: 'u-me', permissions: ['payments.read'], restrictLocations: true, warehouseIds: ['w-1'] }
    const server = api({ oneWarehouse: true })
    open()

    await shown()
    await waitFor(() => expect(server.days().at(-1)).toBe('/api/payments/day-totals?warehouseId=w-1'))
  })

  it('names what each till holds under all of them, and opens next time on the till chosen', async () => {
    closesTheTill()
    api()
    open()

    const gənclik = await screen.findByRole('button', { name: /^Gənclik/ })
    expect(screen.getByRole('heading', { name: az['dayTotal.inTills'] })).toBeTruthy()
    expect(text(gənclik)).toBe('Gənclik1 637,00 ₼')
    // Cash of no shop is named only where there is some.
    expect(screen.queryByText(az['till.noShop'])).toBeNull()

    fireEvent.click(gənclik)
    await inTill()
    expect(tillBox().value).toBe('w-1')

    cleanup()
    open()
    await inTill()
    expect(tillBox().value).toBe('w-1')

    fireEvent.change(tillBox(), { target: { value: '' } })
    cleanup()
    open()
    await screen.findByRole('heading', { name: az['dayTotal.inTills'] })
    expect(tillBox().value).toBe('')
  })

  it('folds the money recorded on a phone, and puts "Print" after it', async () => {
    onAPhone()
    closesTheTill()
    localStorage.setItem('erpcore.till.u-me.', 'w-1')
    api()
    open()

    await inTill()
    expect(screen.getByText(az['dayTotal.lastTill'])).toBeTruthy()
    expect(text(document.querySelector('.day-till-lead')!)).toBe('1 637,00 ₼')
    const money = await waitFor(() => folded()!)
    expect(money.open).toBe(false)
    expect(money.querySelector('summary')!.textContent).toBe(az['dayTotal.money.today'])
    await waitFor(() => expect(money.querySelector('.day-figures')).toBeTruthy())
    expect(money.compareDocumentPosition(button(az['reports.print'])) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
  })

  it('leaves the money open where no till figure stands above it', async () => {
    onAPhone()
    const server = api({ oneWarehouse: true })
    open()

    await shown()
    expect(folded()).toBeNull()
    expect(server.asked.filter((path) => path.startsWith('/api/payments/tills'))).toEqual([])
  })
})

describe("counting the drawer from the day total (ERPCO-975)", () => {
  const counts = () => screen.queryByRole('button', { name: az['tillCount.title'] })
  const mayWrite = () => (session.user = { userId: 'u-me', permissions: ['payments.read', 'payments.write'] })

  it('counts the one till shown, for today only, and comes back to the day total', async () => {
    mayWrite()
    api()
    open()
    await shown()
    // All the tills together are not one drawer.
    expect(counts()).toBeNull()

    fireEvent.change(tillBox(), { target: { value: 'w-1' } })
    fireEvent.click(await screen.findByRole('button', { name: az['tillCount.title'] }))
    expect(await screen.findByRole('textbox', { name: /^Saydığınız pul/ })).toBeTruthy()

    fireEvent.click(button(az['expense.close']))
    await shown()
    fireEvent.change(dateBox(), { target: { value: '2026-12-21' } })
    await waitFor(() => expect(counts()).toBeNull())
  })

  it("is not offered for a closed shop's till", async () => {
    mayWrite()
    api()
    open()
    await shown()
    // Nizami is closed.
    fireEvent.change(tillBox(), { target: { value: 'w-2' } })
    await waitFor(() => expect(tillBox().value).toBe('w-2'))
    await shown()
    expect(counts()).toBeNull()
  })

  it('counts the one till of a company without warehouses', async () => {
    mayWrite()
    api({ noWarehouses: true })
    open()
    await shown()
    fireEvent.click(await screen.findByRole('button', { name: az['tillCount.title'] }))
    expect(await screen.findByRole('textbox', { name: /^Saydığınız pul/ })).toBeTruthy()
  })

  it('is not offered to who may only read the money', async () => {
    api()
    open()
    await shown()
    fireEvent.change(tillBox(), { target: { value: 'w-1' } })
    await waitFor(() => expect(tillBox().value).toBe('w-1'))
    await shown()
    expect(counts()).toBeNull()
  })
})
