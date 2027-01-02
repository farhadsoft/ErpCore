import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { DocumentsContext } from '../components/documentWindows'
import az from '../locales/az.json'
import { ReportsPage } from '../pages/ReportsPage'
import { PaymentsJournal } from './RegisterJournals'

vi.setConfig({ testTimeout: 15_000 })

const session = vi.hoisted(() => ({ user: {} as { permissions: string[]; restrictLocations?: boolean } }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: session.user }) }))

const RIGHTS = ['payments.read', 'sales.read', 'reporting.receivables', 'reporting.sales']

const json = (body: unknown) => new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })
const nothing = { in: '0.00', back: '0.00', undone: { count: 0, amount: '0.00' }, result: '0.00' }
const zero = { current: '0', days1To30: '0', days31To60: '0', days61To90: '0', over90: '0', creditBalance: '0', total: '0' }

const ONE = { currency: 'AZN', total: '59.00', invoices: [{ invoiceId: 'i-1', number: 'FV/16', outstanding: '59.00' }] }
const TWO = {
  currency: 'AZN',
  total: '79.00',
  invoices: [...ONE.invoices, { invoiceId: 'i-2', number: 'FV/17', outstanding: '20.00' }],
}

function api(unpaid: object = ONE, failures = 0) {
  const asked: string[] = []
  let failing = failures
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost')
      asked.push(url.pathname + url.search)
      if (url.pathname === '/api/payments/unpaid-retail') return failing-- > 0 ? new Response('{}', { status: 500 }) : json(unpaid)
      if (url.pathname === '/api/payments/day-totals/unpaid') return json({ date: '2026-12-22', totals: [], invoices: [] })
      if (url.pathname === '/api/payments/day-totals')
        return json({
          date: '2026-12-22',
          currency: 'AZN',
          cash: nothing,
          card: nothing,
          bank: nothing,
          people: [],
          rows: [],
          otherDate: [],
          paidFromAdvances: { total: '0.00', orders: [], openingAdvances: [] },
        })
      if (url.pathname === '/api/inventory/warehouses')
        return json([
          { id: 'w-1', name: 'Gənclik', isActive: true },
          { id: 'w-2', name: 'Nizami', isActive: true },
        ])
      if (url.pathname === '/api/reporting/receivables') return json({ rows: [], totals: zero, oldAdvances: { total: '0.00', rows: [] } })
      return json({})
    }),
  )
  return { asked: () => asked.filter((path) => path.startsWith('/api/payments/unpaid-retail')) }
}

const opened = vi.fn()

function draw(screenToDraw: React.ReactNode) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <DocumentsContext.Provider value={{ open: opened, holdsBack: () => false, gone: () => {} }}>{screenToDraw}</DocumentsContext.Provider>
    </IntlProvider>,
  )
}

function dayTotal() {
  draw(<PaymentsJournal />)
  fireEvent.click(screen.getByRole('tab', { name: az['dayTotal.tab'] }))
}

const line = () => document.querySelector('.unpaid-retail')
const said = () => line()!.textContent!.replace(/\u00a0/g, ' ')

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  opened.mockReset()
})

describe('unpaid retail sales', () => {
  it('stand on the day total, for the picked till, and each opens its invoice', async () => {
    session.user = { permissions: RIGHTS }
    const server = api()
    dayTotal()
    await waitFor(() => expect(line()).toBeTruthy())

    expect(said()).toContain('Ödənilməmiş pərakəndə satış: 1 qaimə, 59,00 ₼')
    expect(said()).toContain(az['retail.unpaid.anyDate'])
    expect(server.asked()).toEqual(['/api/payments/unpaid-retail'])
    fireEvent.click(screen.getByRole('button', { name: 'FV/16' }))
    expect(opened).toHaveBeenCalledWith({ type: 'invoice', id: 'i-1' })

    await screen.findByRole('option', { name: 'Nizami' })
    fireEvent.change(screen.getByLabelText(az['payment.till']), { target: { value: 'w-2' } })
    await waitFor(() => expect(server.asked()).toContain('/api/payments/unpaid-retail?warehouseId=w-2'))
  })

  it('stand above the receivables, counted together, and are not asked for another report', async () => {
    session.user = { permissions: RIGHTS }
    const server = api(TWO)
    draw(<ReportsPage initialTab="sales" />)
    expect(server.asked()).toEqual([])

    fireEvent.click(screen.getByRole('button', { name: az['reports.tab.receivables'] }))
    await waitFor(() => expect(line()).toBeTruthy())
    expect(said()).toContain('Ödənilməmiş pərakəndə satış: 2 qaimə, 79,00 ₼')
    expect(said()).not.toContain(az['retail.unpaid.anyDate'])
    expect(screen.getByRole('button', { name: 'FV/17' })).toBeTruthy()
  })

  it('name the invoice without a link for a member who may not read sales', async () => {
    session.user = { permissions: ['payments.read'] }
    api()
    dayTotal()
    await waitFor(() => expect(line()).toBeTruthy())

    expect(said()).toContain('FV/16')
    expect(screen.queryByRole('button', { name: 'FV/16' })).toBeNull()
  })

  it.each([
    ['may not read payments', { permissions: ['reporting.receivables'] }],
    ['is limited to shops', { permissions: RIGHTS, restrictLocations: true }],
  ])('are not asked for by a member who %s', async (_who, user) => {
    session.user = user
    const server = api()
    draw(<ReportsPage initialTab="receivables" />)
    await screen.findByText(az['journal.empty.rowsFiltered'])

    expect(server.asked()).toEqual([])
    expect(line()).toBeNull()
  })

  it.each([
    ['on the day total', dayTotal],
    ['above the receivables', () => draw(<ReportsPage initialTab="receivables" />)],
  ])('say %s that they could not be checked, and are read again on request', async (_where, open) => {
    session.user = { permissions: RIGHTS }
    const server = api(ONE, 1)
    open()

    await screen.findByText(az['retail.unpaid.unchecked'])
    expect(line()).toBeNull()

    fireEvent.click(screen.getByRole('button', { name: az['journal.retry'] }))
    await waitFor(() => expect(line()).toBeTruthy())
    expect(said()).toContain('FV/16')
    expect(screen.queryByText(az['retail.unpaid.unchecked'])).toBeNull()
    expect(server.asked()).toHaveLength(2)
  })

  it('leave no line when none owes', async () => {
    session.user = { permissions: RIGHTS }
    const server = api({ currency: 'AZN', total: '0.00', invoices: [] })
    dayTotal()
    await waitFor(() => expect(server.asked()).toHaveLength(1))
    await screen.findByText(az['dayTotal.empty'])

    expect(line()).toBeNull()
  })
})
