import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import en from '../locales/en.json'
import { ReportsPage } from './ReportsPage'

vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { permissions: ['*'] } }) }))

/* UI redesign v1, the report pattern: parameters, Generate (Ctrl+Enter), Print, summary line, subtotals and a grand total. */

const reconciliation = {
  matches: true,
  subLedger: '0.00',
  ledger: '0.00',
  difference: '0.00',
  pendingPostings: 0,
  unresolvedFailures: 0,
  notPostedToLedger: '0.00',
  currency: 'AZN',
  note: null,
}

// Past what a float holds exactly: a total added or re-read as a number would lose its last digits.
const sales = {
  groupBy: 'customer',
  rows: [
    { key: '1', label: 'Alpha', net: '9007199254740993.10', vat: '0.20', gross: '9007199254740993.30', quantity: '1.0001' },
    { key: '2', label: 'Beta', net: '0.20', vat: '0.10', gross: '0.30', quantity: '2' },
  ],
  totals: { net: '9007199254740993.30', vat: '0.30', gross: '9007199254740993.60', quantity: '3.0001' },
  reconciliation,
}

function stub() {
  const reads: string[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: new Date().toISOString().slice(0, 10) }))
      const url = new URL(String(input), 'http://localhost')
      if (url.pathname === '/api/inventory/warehouses') return new Response('[]', { status: 200 })
      // The column names ask whether the company pays VAT (decision 195): not a read of the report.
      if (url.pathname === '/api/sales/vat-status') return new Response(JSON.stringify({ isVatPayer: true }), { status: 200 })
      // The head of the printed page names the company (ERPCO-1048): not a read of the report either.
      if (url.pathname === '/api/identity/company') return new Response('{}', { status: 200 })
      reads.push(url.pathname)
      return new Response(JSON.stringify(url.pathname === '/api/reporting/sales' ? sales : {}), { status: 200 })
    }),
  )
  return reads
}

const receivables = {
  rows: [{ customerId: '3', customerName: 'Gamma', current: '1', days1To30: '0', days31To60: '0', days61To90: '0', over90: '0', creditBalance: '0', total: '1' }],
  oldAdvances: { total: '0.00', rows: [] },
  totals: { current: '1', days1To30: '0', days31To60: '0', days61To90: '0', over90: '0', creditBalance: '0', total: '1' },
  reconciliation,
}

function open(tab?: 'sales' | 'receivables') {
  render(
    <IntlProvider locale="en" messages={en} defaultLocale="en">
      <ReportsPage initialTab={tab} />
    </IntlProvider>,
  )
}

describe('the report pattern', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('shows the grand total digit for digit as the server sent it', async () => {
    stub()
    open()

    const table = await screen.findByRole('table')
    const total = within(table).getAllByRole('row').at(-1)!
    expect(total.textContent!.replace(/[^0-9.]/g, '')).toBe(
      ['9007199254740993.30', '0.30', '9007199254740993.60', '3.0001'].join(''),
    )
  })

  it('heads the figures with what they are of, when they were made and how many lines there are', async () => {
    stub()
    open()
    await screen.findByRole('table')

    expect(screen.getByRole('heading', { level: 2, name: en['nav.item.salesAnalysis'] })).toBeTruthy()
    const facts = [...document.querySelectorAll('.report-summary li')].map((fact) => fact.textContent)
    expect(facts).toHaveLength(4)
    expect(facts[0]).toMatch(/^Period: /)
    expect(facts[1]).toBe(`${en['reports.groupBy']}: ${en['reports.group.customer']}`)
    expect(facts[2]).toMatch(/^Made .*\d{1,2}:\d{2}/)
    expect(facts[3]).toBe('2 lines')
  })

  it.each([
    ['sales', 'reports.from', 'Alpha'],
    ['receivables', 'reports.asOf', 'Gamma'],
  ] as const)('shows no %s figures under a date they do not answer', async (tab, field, name) => {
    let fail = false
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: new Date().toISOString().slice(0, 10) }))
        const url = new URL(String(input), 'http://localhost')
        if (url.pathname === '/api/inventory/warehouses') return new Response('[]', { status: 200 })
        if (fail) return new Response('{}', { status: 500 })
        return new Response(JSON.stringify(url.pathname === '/api/reporting/sales' ? sales : receivables), { status: 200 })
      }),
    )
    open(tab)
    await screen.findByRole('cell', { name })

    fail = true
    fireEvent.change(screen.getByLabelText(en[field]), { target: { value: '2020-01-01' } })

    // While the second read runs, and after it has failed.
    expect(screen.queryByRole('table')).toBeNull()
    expect(document.querySelector('.report-summary')).toBeNull()
    await screen.findByRole('alert')
    expect(screen.queryByRole('table')).toBeNull()
    expect(document.querySelector('.report-summary')).toBeNull()
  })

  it('reads the report again on Generate and on Ctrl+Enter', async () => {
    const reads = stub()
    open()
    await screen.findByRole('table')
    expect(reads).toHaveLength(1)

    fireEvent.click(screen.getByRole('button', { name: en['reports.generate'] }))
    await waitFor(() => expect(reads).toHaveLength(2))

    fireEvent.keyDown(window, { key: 'Enter', ctrlKey: true })
    await waitFor(() => expect(reads).toHaveLength(3))
  })

  it('prints through the browser', async () => {
    stub()
    const print = vi.fn()
    vi.stubGlobal('print', print)
    open()

    fireEvent.click(await screen.findByRole('button', { name: en['reports.print'] }))

    expect(print).toHaveBeenCalledTimes(1)
  })
})
