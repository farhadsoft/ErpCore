import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { DocumentsContext } from '../components/documentWindows'
import { rememberChoice } from '../employees/memory'
import az from '../locales/az.json'
import { PaymentsJournal } from './RegisterJournals'

/* The day total on paper (ERPCO-772): one till's figures, read when it is printed, and never a sheet with a part missing. */

vi.setConfig({ testTimeout: 15_000 })

const session = vi.hoisted(() => ({ user: {} as Record<string, unknown> }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: session.user }) }))

const TODAY = '2026-12-27'
const CASHIER = ['payments.read', 'payments.write', 'sales.read', 'identity.employees.read']
const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
const figures = (into: string, back: string, result: string) => ({ in: into, back, undone: { count: 0, amount: '0.00' }, result })

const TILL = {
  date: TODAY,
  start: '150.00',
  sales: '1284.60',
  returned: '45.60',
  advancesIn: '200.00',
  advancesBack: '0.00',
  expenses: '62.00',
  supplierPayments: '300.00',
  transfers: '-500.00',
  ownerMoney: '0.00',
  now: '727.00',
  waiting: { count: 0, amount: '0.00' },
  currency: 'AZN',
}
const invoice = (n: number, amount: string, outstanding: string, currency = 'AZN') => ({
  invoiceId: `i-${n}`,
  number: `FV/${n}`,
  customerId: `c-${n}`,
  customerName: `Alıcı ${n}`,
  amount,
  outstanding,
  currency,
})
const OWED: Record<string, object> = {
  'i-1': { invoiceId: 'i-1', gross: '420.00', credited: '0.00', paid: '100.00', outstanding: '320.00', currency: 'AZN' },
  'i-2': { invoiceId: 'i-2', gross: '86.40', credited: '20.00', paid: '0.00', outstanding: '66.40', currency: 'AZN' },
}
const SOLD = { totals: [{ amount: '386.40', currency: 'AZN' }], invoices: [invoice(1, '420.00', '320.00'), invoice(2, '86.40', '66.40')] }

const EMPLOYEES = [
  { id: 'e-1', name: 'Aygün Məmmədova', warehouseId: null, userId: 'u-me', isActive: true },
  { id: 'e-2', name: 'Elçin Həsənov', warehouseId: null, userId: null, isActive: true },
]

type Answers = { sold?: object; owed?: Record<string, object>; shops?: number; till?: () => Response | Promise<Response>; employees?: () => Response }

function api({ sold = SOLD, owed = OWED, shops = 2, till = () => json(TILL), employees = () => json(EMPLOYEES) }: Answers = {}) {
  const asked: URL[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost')
      asked.push(url)
      const date = url.searchParams.get('date') || TODAY
      switch (url.pathname) {
        case '/api/payments/day-totals':
          return json({
            date,
            currency: 'AZN',
            cash: figures('1484.60', '45.60', '1439.00'),
            card: figures('640.00', '0.00', '640.00'),
            bank: figures('500.00', '0.00', '500.00'),
            people: [],
            rows: [],
            otherDate: [],
            paidFromAdvances: { total: '0.00', orders: [], openingAdvances: [] },
          })
        case '/api/payments/day-totals/till':
          return till()
        case '/api/payments/day-totals/unpaid':
          return json({ ...sold, date })
        case '/api/payments/receivables':
          return json(url.searchParams.getAll('invoiceId').flatMap((id) => owed[id] ?? []))
        case '/api/identity/employees':
          return employees()
        case '/api/inventory/warehouses':
          return json([
            { id: 'w-1', name: 'Gənclik', isActive: true },
            { id: 'w-2', name: 'Nizami', isActive: true },
          ].slice(0, shops))
        default:
          return json({ today: TODAY })
      }
    }),
  )
  return { asked: (path: string) => asked.filter((url) => url.pathname === path) }
}

const printed = vi.fn()
beforeEach(() => {
  printed.mockReset()
  vi.stubGlobal('print', printed)
})
afterEach(() => {
  cleanup()
  localStorage.clear()
  vi.unstubAllGlobals()
})

function open({ warehouseIds, permissions = CASHIER }: { warehouseIds?: string[]; permissions?: string[] } = {}) {
  session.user = {
    userId: 'u-me',
    tenantId: 't-1',
    email: 'kassa1@demo.example.com',
    permissions,
    ...(warehouseIds && { restrictLocations: true, warehouseIds }),
  }
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <DocumentsContext.Provider value={{ open: vi.fn(), holdsBack: () => false, gone: () => {} }}>
        <PaymentsJournal userId="u-me" />
      </DocumentsContext.Provider>
    </IntlProvider>,
  )
  fireEvent.click(screen.getByRole('tab', { name: az['dayTotal.tab'] }))
}

const press = async () => fireEvent.click(await screen.findByRole('button', { name: az['reports.print'] }))
const isPrinted = () => waitFor(() => expect(printed).toHaveBeenCalledTimes(1))
const sheet = () => document.querySelector<HTMLElement>('.day-print')
const plain = (element: Element) => element.textContent!.replace(/−/g, '-').replace(/\s/g, ' ')
const tables = () =>
  [...sheet()!.querySelectorAll('.print-lines')].map((table) =>
    [...table.querySelectorAll('tr')].map((row) => [...row.children].map(plain)).filter((cells) => !cells[0].includes(az['dayTotal.print.handedOver'])),
  )
const headings = () => [...sheet()!.querySelectorAll('h2')].map(plain)
/** Time enough for a print that must not come. */
const settle = () => act(async () => void (await new Promise((resolve) => setTimeout(resolve, 30))))

describe('the printed day total', () => {
  it('has the till with its zero lines, the methods, what is unpaid, and room to write the count', async () => {
    api()
    open({ warehouseIds: ['w-1'] })
    await press()
    await isPrinted()

    expect(sheet()!.querySelector('h1')!.textContent).toBe('Kassa: günün yekunu')
    expect(plain(sheet()!.querySelector('.print-number')!)).toMatch(/^27\.12\.2026 \d\d:\d\d$/)
    expect([...sheet()!.querySelectorAll('dd')].map(plain)).toEqual(['Gənclik', 'Aygün Məmmədova'])
    const [cash, methods, unpaid] = tables()
    expect(cash).toEqual([
      ['Günün əvvəli', '150,00'],
      ['Satışdan və borcdan gələn', '1 284,60'],
      ['Müştərilərdən alınan avans', '200,00'],
      ['Müştərilərə qaytarılan', '-45,60'],
      ['Qaytarılan avans', '0,00'],
      ['Xərclər', '-62,00'],
      ['Təchizatçılara ödənilən', '-300,00'],
      ['Köçürmələr', '-500,00'],
      ['Sahibkarın pulu', '0,00'],
      ['Kassada olmalıdır (nağd)', '727,00 ₼'],
    ])
    expect(methods.slice(1)).toEqual([
      ['Nağd', '1 484,60', '45,60', '0,00', '1 439,00'],
      ['Kart', '640,00', '0,00', '0,00', '640,00'],
      ['Bank', '500,00', '0,00', '0,00', '500,00'],
      ['Cəmi', '2 624,60', '45,60', '0,00', '2 579,00'],
    ])
    // Goods given back are named: the amount less what was paid would not be what is left.
    expect(unpaid.slice(1)).toEqual([
      ['FV/1', 'Alıcı 1', '420,00', '100,00', '320,00'],
      ['FV/2', 'Alıcı 2Kredit qaimələri: -20,00', '86,40', '0,00', '66,40'],
      ['2 sətir386,40'],
    ])
    expect(headings()).toEqual(['Nağd pul', 'Bu gün satılıb, ödənilməyib'])
    expect([...sheet()!.querySelectorAll('.print-day-count p')].map(plain)).toEqual(['Sayıldı:', 'Fərq:'])
    expect(plain(sheet()!)).toMatch(/Təhvil verdi:.*Qəbul etdi:.*Çap edildi: /)
  })

  it('leaves the page after printing, and reads the figures again for the next sheet', async () => {
    let now = '727.00'
    api({ till: () => json({ ...TILL, now }) })
    open({ warehouseIds: ['w-1'] })
    await press()
    await isPrinted()
    fireEvent(window, new Event('afterprint'))
    expect(sheet()).toBeNull()
    // Ctrl+P then prints the screen, and not the sheet of a minute ago.
    fireEvent(window, new Event('beforeprint'))
    expect(sheet()).toBeNull()

    now = '700.00'
    await press()
    await waitFor(() => expect(printed).toHaveBeenCalledTimes(2))
    expect(tables()[0].at(-1)).toEqual(['Kassada olmalıdır (nağd)', '700,00 ₼'])
  })

  it('has no till and no count for a day gone by, and dates the unpaid sales', async () => {
    api()
    open({ warehouseIds: ['w-1'] })
    // The dates know the day once the first answers are here.
    await screen.findByRole('button', { name: 'FV/1' })
    fireEvent.click(screen.getByRole('button', { name: az['dayTotal.previous'] }))
    await press()
    await isPrinted()

    expect(plain(sheet()!.querySelector('.print-number')!)).toBe('26.12.2026')
    expect(headings()).toEqual(['26.12.2026 tarixində satılıb, hələ ödənilməyib'])
    expect(tables()).toHaveLength(2)
    expect(sheet()!.querySelector('.print-day-count')).toBeNull()
  })

  it('prints a day gone by without asking for the till, which its sheet does not have', async () => {
    let fails = false
    const server = api({ till: () => (fails ? json({ title: 'x' }, 500) : json(TILL)) })
    open({ warehouseIds: ['w-1'] })
    await screen.findByRole('button', { name: 'FV/1' })
    fireEvent.click(screen.getByRole('button', { name: az['dayTotal.previous'] }))
    await settle()
    fails = true
    const before = server.asked('/api/payments/day-totals/till').length
    await press()
    await isPrinted()

    expect(server.asked('/api/payments/day-totals/till')).toHaveLength(before)
    expect(plain(sheet()!.querySelector('.print-number')!)).toBe('26.12.2026')
  })

  it('does not ask for the till for an unlimited member without the right to money paid out', async () => {
    const server = api({ shops: 1 })
    open()
    await press()
    await isPrinted()

    expect(server.asked('/api/payments/day-totals/till')).toEqual([])
    expect(plain(sheet()!)).not.toContain('Kassada olmalıdır (nağd)')
    // One shop: there is no till to choose, and the sheet is of that one.
    expect(server.asked('/api/payments/day-totals').at(-1)!.searchParams.get('warehouseId')).toBe('w-1')
  })

  it('asks for one till while all of them are shown together', async () => {
    api()
    open()
    await screen.findByRole('option', { name: 'Nizami' })
    await press()
    await screen.findByText(az['dayTotal.print.chooseTill'])
    await settle()
    expect(printed).not.toHaveBeenCalled()

    fireEvent.change(screen.getByLabelText(az['payment.till']), { target: { value: 'w-2' } })
    expect(screen.queryByText(az['dayTotal.print.chooseTill'])).toBeNull()
    await press()
    await isPrinted()
    expect(plain(sheet()!.querySelector('dd')!)).toBe('Nizami')
  })

  it('says that all is paid instead of an empty table', async () => {
    api({ sold: { totals: [], invoices: [] } })
    open({ warehouseIds: ['w-1'] })
    await press()
    await isPrinted()

    expect(tables()).toHaveLength(2)
    expect(within(sheet()!).getByText(az['dayTotal.unpaid.noneToday'])).toBeTruthy()
    expect(sheet()!.querySelectorAll('.print-signatures > div')).toHaveLength(2)
  })

  it('names another currency, and adds no two of them together', async () => {
    api({
      sold: {
        totals: [{ amount: '320.00', currency: 'AZN' }, { amount: '50.00', currency: 'EUR' }],
        invoices: [invoice(1, '420.00', '320.00'), invoice(3, '50.00', '50.00', 'EUR')],
      },
      owed: { ...OWED, 'i-3': { invoiceId: 'i-3', credited: '0.00', paid: '0.00', outstanding: '50.00', currency: 'EUR' } },
    })
    open({ warehouseIds: ['w-1'] })
    await press()
    await isPrinted()

    expect(tables()[2].at(-1)).toEqual(['2 sətir320,00 · 50,00 EUR'])
  })

  it('asks for what was paid a hundred invoices at a time', async () => {
    const many = Array.from({ length: 130 }, (_, i) => invoice(i + 1, '10.00', '10.00'))
    const server = api({
      sold: { totals: [{ amount: '1300.00', currency: 'AZN' }], invoices: many },
      owed: Object.fromEntries(many.map((each) => [each.invoiceId, { ...each, credited: '0.00', paid: '0.00' }])),
    })
    open({ warehouseIds: ['w-1'] })
    await press()
    await isPrinted()

    expect(server.asked('/api/payments/receivables').map((url) => url.searchParams.getAll('invoiceId').length)).toEqual([100, 30])
    expect(tables()[2]).toHaveLength(132)
  })

  it('names the employee last chosen on this device', async () => {
    api()
    rememberChoice('u-me.t-1', 'e-2', 'Elçin Həsənov')
    open({ warehouseIds: ['w-1'] })
    await press()
    await isPrinted()

    expect(plain(sheet()!.querySelectorAll('dd')[1])).toBe('Elçin Həsənov')
  })

  it('keeps the name chosen on this device when the employees cannot be read', async () => {
    api({ employees: () => json({ title: 'x' }, 500) })
    rememberChoice('u-me.t-1', 'e-2', 'Elçin Həsənov')
    open({ warehouseIds: ['w-1'] })
    await press()
    await isPrinted()

    expect(plain(sheet()!.querySelectorAll('dd')[1])).toBe('Elçin Həsənov')
  })

  it('names the member, not the one chosen on this device who no longer works here', async () => {
    api({ employees: () => json([EMPLOYEES[0], { ...EMPLOYEES[1], isActive: false }]) })
    rememberChoice('u-me.t-1', 'e-2', 'Elçin Həsənov')
    open({ warehouseIds: ['w-1'] })
    await press()
    await isPrinted()

    expect(plain(sheet()!.querySelectorAll('dd')[1])).toBe('Aygün Məmmədova')
  })

  it('names the start of the e-mail when nobody is known', async () => {
    api({ employees: () => json({ title: 'x' }, 500) })
    open({ warehouseIds: ['w-1'] })
    await press()
    await isPrinted()

    expect(plain(sheet()!.querySelectorAll('dd')[1])).toBe('kassa1')
  })

  it.each<[string, Answers]>([
    ['the till cannot be read', { till: () => json({ title: 'x' }, 500) }],
    ['what was paid on an invoice is not known', { owed: { 'i-1': OWED['i-1'] } }],
  ])('prints nothing and says what to do when %s', async (_, answers) => {
    api(answers)
    open({ warehouseIds: ['w-1'] })
    await press()
    await screen.findByText(az['dayTotal.print.failed'])
    await settle()
    expect(printed).not.toHaveBeenCalled()
    expect(sheet()).toBeNull()
  })

  it('gives up the sheet when another day is chosen before it is read', async () => {
    let asks = 0
    // The first read is the screen's own; the sheet's never ends.
    api({ till: () => (asks++ ? new Promise<Response>(() => {}) : json(TILL)) })
    open({ warehouseIds: ['w-1'] })
    await screen.findByText('Satışdan və borcdan gələn')
    await screen.findByRole('button', { name: 'FV/1' })
    await press()
    await screen.findByText(az['dayTotal.print.waiting'])
    fireEvent.click(screen.getByRole('button', { name: az['dayTotal.previous'] }))

    expect(screen.queryByText(az['dayTotal.print.waiting'])).toBeNull()
    await settle()
    expect(printed).not.toHaveBeenCalled()
  })
})
