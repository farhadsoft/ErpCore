import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { PaymentsJournal } from './RegisterJournals'

vi.setConfig({ testTimeout: 15_000 })

vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-me', permissions: ['payments.read'] } }) }))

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
  paidFromAdvances: { total: '0.00', orders: [] },
}

const LISTED = [
  { id: 'p-2', reversedById: 'p-3' },
  { id: 'p-3', reversesId: 'p-2', reason: 'Səhv məbləğ' },
]

type Options = { day?: object; status?: number; tills?: boolean; names?: boolean; marks?: boolean }

function api({ day = DAY, status = 200, tills = true, names = true, marks = true }: Options = {}) {
  const asked: string[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost')
      asked.push(url.pathname + url.search)
      if (url.pathname === '/api/payments/day-totals')
        return status === 200
          ? json({ ...day, date: url.searchParams.get('date') ?? TODAY })
          : json({ title: 'Forbidden' }, status)
      if (url.pathname === '/api/payments/day-totals/unpaid') return json({ date: TODAY, totals: [], invoices: [] })
      if (url.pathname === '/api/payments/payments') return marks ? json(url.searchParams.has('from') ? LISTED : []) : json({}, 500)
      if (url.pathname === '/api/inventory/warehouses')
        return tills
          ? json([
              { id: 'w-1', name: 'Gənclik', isActive: true },
              { id: 'w-2', name: 'Nizami', isActive: false },
            ])
          : json({ title: 'Forbidden' }, 403)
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
})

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
