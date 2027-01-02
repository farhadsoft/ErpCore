import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { DocumentsContext } from '../components/documentWindows'
import az from '../locales/az.json'
import { PaymentsJournal } from './RegisterJournals'

vi.setConfig({ testTimeout: 15_000 })

const session = vi.hoisted(() => ({
  user: {} as { permissions: string[]; restrictLocations?: boolean; warehouseIds?: string[] },
}))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: session.user }) }))

const TODAY = '2026-12-22'
const CASHIER = ['payments.read', 'payments.write', 'sales.read']
const json = (body: unknown) => new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })
const nothing = { in: '0.00', back: '0.00', undone: { count: 0, amount: '0.00' }, result: '0.00' }

const TILL = {
  date: TODAY,
  start: '0.00',
  sales: '140.00',
  returned: '0.00',
  advancesIn: '0.00',
  advancesBack: '0.00',
  expenses: '15.00',
  supplierPayments: '0.00',
  transfers: '0.00',
  ownerMoney: '0.00',
  now: '125.00',
  waiting: { count: 0, amount: '0.00' },
  currency: 'AZN',
}

const SOLD = {
  date: TODAY,
  totals: [{ amount: '13.60', currency: 'AZN' }],
  invoices: [
    { invoiceId: 'i-7', number: 'FV/7', customerId: 'c-1', customerName: 'Şəfəq MMC', amount: '23.60', outstanding: '13.60', currency: 'AZN' },
  ],
}

function api(sold: object = SOLD) {
  const asked: string[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost')
      asked.push(url.pathname + url.search)
      if (url.pathname === '/api/payments/day-totals')
        return json({
          date: url.searchParams.get('date') ?? TODAY,
          currency: 'AZN',
          cash: nothing,
          card: nothing,
          bank: nothing,
          people: [],
          rows: [],
          otherDate: [],
          paidFromAdvances: { total: '0.00', orders: [], openingAdvances: [] },
        })
      if (url.pathname === '/api/payments/day-totals/till') return json(TILL)
      if (url.pathname === '/api/payments/day-totals/unpaid') return json({ ...sold, date: url.searchParams.get('date') ?? TODAY })
      if (url.pathname === '/api/inventory/warehouses')
        return json([
          { id: 'w-1', name: 'Gənclik', isActive: true },
          { id: 'w-2', name: 'Nizami', isActive: true },
          { id: 'w-3', name: 'Xətai', isActive: true },
        ])
      return json({ today: TODAY })
    }),
  )
  return {
    asked: (path: string) => asked.filter((each) => each === path || each.startsWith(`${path}?`)),
  }
}

function open(warehouseIds?: string[], permissions = CASHIER, initialShop?: string) {
  session.user = { permissions, ...(warehouseIds && { restrictLocations: true, warehouseIds }) }
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <DocumentsContext.Provider value={{ open: vi.fn(), holdsBack: () => false, gone: () => {} }}>
        <PaymentsJournal userId="u-me" initialShop={initialShop} />
      </DocumentsContext.Provider>
    </IntlProvider>,
  )
  if (!initialShop) fireEvent.click(screen.getByRole('tab', { name: az['dayTotal.tab'] }))
}

const plain = (element: Element) => element.textContent!.replace(/\u2212/g, '-').replace(/\u00a0/g, ' ')
const tillLines = () => Array.from(document.querySelectorAll('.till-lines > div'), plain)

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('the end of a shop day (decision 183)', () => {
  it('names the only own shop, shows what should be in its till without the zero lines, and what is unpaid', async () => {
    const server = api()
    open(['w-1'])

    await screen.findByText('Kassa: Gənclik')
    await screen.findByRole('button', { name: 'FV/7' })
    await waitFor(() => expect(tillLines()).toEqual(['Günün əvvəli0,00 ₼', 'Satışdan və borcdan gələn140,00 ₼', 'Xərclər-15,00 ₼', 'İndi125,00 ₼']))
    expect(screen.getByRole('heading', { name: az['dayTotal.inTill'] })).toBeTruthy()
    expect(screen.getByRole('heading', { name: /^Bu gün satılıb, ödənilməyib: 1 qaimə, 13,60/ })).toBeTruthy()
    expect(screen.getByRole('heading', { name: az['dayTotal.money.today'] })).toBeTruthy()
    expect(screen.getByRole('button', { name: az['retail.unpaid.take'] })).toBeTruthy()
    expect(screen.queryByRole('combobox')).toBeNull()
    expect(server.asked('/api/payments/day-totals')).toEqual(['/api/payments/day-totals?warehouseId=w-1'])
    expect(server.asked('/api/payments/unpaid-retail')).toEqual([])
  })

  it('opens on the day total of the shop it was asked for (ERPCO-809)', async () => {
    const server = api()
    open(undefined, ['payments.read'], 'w-2')

    await screen.findByRole('option', { name: 'Nizami' })
    expect(screen.getByRole('tab', { name: az['dayTotal.tab'] }).getAttribute('aria-selected')).toBe('true')
    expect(screen.getByLabelText<HTMLSelectElement>(az['payment.till']).value).toBe('w-2')
    expect(server.asked('/api/payments/day-totals')).toEqual(['/api/payments/day-totals?warehouseId=w-2'])
  })

  it('opens on today’s day total, under its own name, from the menu line (ERPCO-809)', async () => {
    api()
    session.user = { permissions: ['payments.read'] }
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <DocumentsContext.Provider value={{ open: vi.fn(), holdsBack: () => false, gone: () => {} }}>
          <PaymentsJournal userId="u-me" dayTotal />
        </DocumentsContext.Provider>
      </IntlProvider>,
    )

    await screen.findByRole('option', { name: 'Nizami' })
    expect(screen.getByRole('heading', { level: 2, name: az['dayTotal.tab'] })).toBeTruthy()
    expect(screen.getByRole('tab', { name: az['dayTotal.tab'] }).getAttribute('aria-selected')).toBe('true')
  })

  it('offers two own shops and no other, never all of them together', async () => {
    const server = api()
    open(['w-1', 'w-2'])

    await screen.findByRole('option', { name: 'Nizami' })
    const select = screen.getByLabelText<HTMLSelectElement>(az['payment.till'])
    expect(within(select).getAllByRole('option').map((option) => option.textContent)).toEqual(['Gənclik', 'Nizami'])
    fireEvent.change(select, { target: { value: 'w-2' } })
    await waitFor(() => expect(server.asked('/api/payments/day-totals/till')).toContain('/api/payments/day-totals/till?warehouseId=w-2'))
  })

  it('shows the till for today only, and words the unpaid list by its date', async () => {
    api({ date: TODAY, totals: [], invoices: [] })
    open(['w-1'])
    await screen.findByText(az['dayTotal.unpaid.noneToday'])

    fireEvent.click(screen.getByRole('button', { name: az['dayTotal.previous'] }))

    await screen.findByText(az['dayTotal.inTillToday'])
    await screen.findByText('21.12.2026 tarixində satılanların hamısı ödənilib.')
    expect(tillLines()).toEqual([])
  })

  it('offers no payment to a member who may not record money', async () => {
    api()
    open(['w-1'], ['payments.read', 'sales.read'])

    await screen.findByRole('button', { name: 'FV/7' })
    expect(screen.queryByRole('button', { name: az['retail.unpaid.take'] })).toBeNull()
  })

  it('does not ask for the till for an unlimited member without the right to money paid out', async () => {
    const server = api()
    open()
    await screen.findByRole('option', { name: 'Nizami' })
    fireEvent.change(screen.getByLabelText(az['payment.till']), { target: { value: 'w-1' } })

    await screen.findByRole('button', { name: 'FV/7' })
    expect(server.asked('/api/payments/day-totals/till')).toEqual([])
  })
})

describe('taking money from the unpaid list (ERPCO-758, look of 28 Dec)', () => {
  const invoice = (n: number, customerName = `Alıcı ${n}`) => ({
    invoiceId: `i-${n}`,
    number: `FV/${n}`,
    customerId: `c-${n}`,
    customerName,
    amount: '20.00',
    outstanding: '20.00',
    currency: 'AZN',
  })

  /** Unpaid invoices; a payment takes its invoice off the list, or with `lost` gets no answer. */
  function money({ lost = false, count = 3 } = {}) {
    api()
    const inner = fetch
    let invoices = Array.from({ length: count }, (_, i) => invoice(i + 1))
    const keys: string[] = []
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url = new URL(String(input), 'http://localhost')
        if (url.pathname === '/api/payments/day-totals/unpaid') return json({ date: TODAY, totals: [], invoices })
        if (url.pathname.startsWith('/api/payments/receivables/')) return json({ currency: 'AZN', outstanding: '20.00' })
        if (url.pathname === '/api/payments/payments' && init?.method === 'POST') {
          keys.push(new Headers(init.headers).get('Idempotency-Key')!)
          if (lost) throw new TypeError('network')
          const { invoiceId } = JSON.parse(String(init.body)) as { invoiceId: string }
          invoices = invoices.filter((each) => each.invoiceId !== invoiceId)
          return json({ id: 'p-1' })
        }
        return inner(input, init)
      }),
    )
    return { keys }
  }

  const row = async (number: string) => (await screen.findByRole('button', { name: number })).closest('tr')!
  const take = async (number: string) => within(await row(number)).getByRole('button', { name: az['retail.unpaid.take'] })

  async function openWindow(number: string) {
    const button = await take(number)
    button.focus()
    fireEvent.click(button)
    const dialog = await screen.findByRole('dialog')
    await waitFor(() => expect(within(dialog).getByLabelText<HTMLInputElement>(az['payment.amount']).value).not.toBe(''))
    // Nothing is saved without the date, and the company's today is read apart from the debt.
    await waitFor(() => expect(dialog.querySelector<HTMLInputElement>('input[type="date"]')!.value).not.toBe(''))
    return dialog
  }

  const save = (dialog: HTMLElement) =>
    fireEvent.click(within(dialog).getByRole('button', { name: az['form.action.save'] }))

  it('names the customer and the invoice in the window', async () => {
    money()
    open(['w-1'])

    const dialog = await openWindow('FV/2')

    const lines = Array.from(dialog.querySelectorAll('.dialog-summary > div'), plain)
    expect(lines.slice(0, 2)).toEqual([`${az['form.field.customer']}Alıcı 2`, `${az['dayTotal.unpaid.invoice']}FV/2`])
  })

  it('goes to the button of the next row after a payment', async () => {
    money()
    open(['w-1'])

    save(await openWindow('FV/2'))

    await waitFor(() => expect(screen.queryByRole('button', { name: 'FV/2' })).toBeNull())
    const next = await take('FV/3')
    await waitFor(() => expect(document.activeElement).toBe(next))
  })

  it('goes to the row before after the last row is paid', async () => {
    money()
    open(['w-1'])

    save(await openWindow('FV/3'))

    await waitFor(() => expect(screen.queryByRole('button', { name: 'FV/3' })).toBeNull())
    const before = await take('FV/2')
    await waitFor(() => expect(document.activeElement).toBe(before))
  })

  it('goes to the heading after the only row is paid', async () => {
    money({ count: 1 })
    open(['w-1'])

    save(await openWindow('FV/1'))

    await waitFor(() => expect(screen.queryByRole('button', { name: 'FV/1' })).toBeNull())
    await waitFor(() => expect(document.activeElement).toBe(document.querySelector('.day-shop-unpaid h3')))
  })

  it('goes back to the same row when the window is cancelled', async () => {
    money()
    open(['w-1'])

    const dialog = await openWindow('FV/2')
    fireEvent.click(within(dialog).getByRole('button', { name: new RegExp(`^${az['journal.confirm.cancel']}`) }))

    await waitFor(async () => expect(document.activeElement).toBe(await take('FV/2')))
  })

  it('repeats a payment whose answer was lost under its own key, also after the list was read again', async () => {
    const server = money({ lost: true })
    open(['w-1'])

    const first = await openWindow('FV/2')
    save(first)
    await within(first).findByRole('alert')
    fireEvent.click(within(first).getByRole('button', { name: new RegExp(`^${az['journal.confirm.cancel']}`) }))
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())

    const second = await openWindow('FV/2')
    save(second)

    await waitFor(() => expect(server.keys).toHaveLength(2))
    expect(server.keys[1]).toBe(server.keys[0])
  })
})
