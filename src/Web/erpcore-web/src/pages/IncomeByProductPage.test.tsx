import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { WindowContext } from '../components/windowContext'
import en from '../locales/en.json'
import type { IncomeReport, IncomeRow } from '../reporting/api'
import { IncomeByProductPage } from './IncomeByProductPage'

const session = vi.hoisted(() => ({ permissions: ['*'] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { permissions: session.permissions } }) }))

// The first test of a file loads the whole page: slow on a busy machine, not stuck (GH #809).
vi.setConfig({ testTimeout: 15_000 })

const row = (productId: string, name: string, over: Partial<IncomeRow> = {}): IncomeRow => ({
  productId,
  name,
  code: `K-${productId}`,
  unit: 'C62',
  quantity: '11.000000',
  sales: '1386.00',
  cost: '1012.00',
  income: '374.00',
  noPrice: false,
  ...over,
})

const report = (over: Partial<IncomeReport> = {}): IncomeReport => ({
  from: '2026-12-01',
  to: '2026-12-23',
  currency: 'AZN',
  showVat: true,
  priceListId: null,
  priceListName: null,
  rows: [
    row('1', 'Battery'),
    row('2', 'Shock absorber', { sales: '243.00', cost: null, income: null, noPrice: true }),
    row('3', 'Fitting', { unit: 'HUR', sales: '90.00', cost: null, income: '90.00' }),
    row('4', 'Hose', { sales: '54.00', cost: '61.60', income: '-7.60' }),
  ],
  rowCount: 4,
  nextCursor: null,
  totals: {
    unit: null,
    quantity: null,
    sales: '1773.00',
    cost: '1073.60',
    income: '456.40',
    noPriceProducts: 1,
    leftOutSales: '243.00',
  },
  reconciliation: null,
  ...over,
})

/** Every address asked, and the report each of them gets. */
function stub(answer: (url: URL) => IncomeReport | Response = () => report()) {
  const asked: URL[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost')
      asked.push(url)
      const bodies: Record<string, unknown> = {
        '/api/identity/company/calendar': { today: '2026-12-23' },
        '/api/inventory/warehouses': [{ id: 'w-1', name: 'Main' }],
        '/api/catalog/price-lists': [
          { id: 'l-1', name: 'Maya', isDefault: false, currency: 'AZN' },
          { id: 'l-2', name: 'Export', isDefault: false, currency: 'USD' },
        ],
      }
      const body = url.pathname === '/api/reporting/income-by-product' ? answer(url) : (bodies[url.pathname] ?? [])
      return body instanceof Response ? body : new Response(JSON.stringify(body), { status: 200 })
    }),
  )
  const reports = () => asked.filter((url) => url.pathname === '/api/reporting/income-by-product')
  return { reports, last: () => reports().at(-1)!.searchParams }
}

/** The page in a window that has been shown again `visit` times. */
const page = (visit: number) => (
  <IntlProvider locale="en" messages={en} defaultLocale="en">
    <WindowContext.Provider value={{ key: 'w', shown: true, visit }}>
      <IncomeByProductPage />
    </WindowContext.Provider>
  </IntlProvider>
)
const show = () => render(page(0))
const many = (first: number, count: number) => Array.from({ length: count }, (_, i) => row(`${first + i}`, `Item ${first + i}`))

const table = async () => (await screen.findByRole('table')) as HTMLTableElement
const line = (grid: HTMLElement, name: string) => within(grid).getByText(name).closest('tr')!
const texts = (tr: Element) => [...tr.children].map((cell) => cell.textContent)

describe('Income by product', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    session.permissions = ['*']
  })

  it('opens on the booked cost for this month, with a line, a total and the sentence about lines without a price', async () => {
    const server = stub()
    show()
    const grid = await table()

    expect(server.last().get('from')).toBe('2026-12-01')
    expect(server.last().get('to')).toBe('2026-12-23')
    expect(server.last().has('priceListId')).toBe(false)
    // Without a price: "no price" for the cost and, on a phone only, in place of the income.
    expect(texts(line(grid, 'Shock absorber')).slice(5)).toEqual(['no price', '—no price'])
    // A service has no cost and its income is its sales.
    expect(texts(line(grid, 'Fitting')).slice(5)).toEqual(['—', '90.00'])
    expect(line(grid, 'Hose').children[6].className).toBe('negative')
    expect(texts(line(grid, 'Total')).slice(3, 6)).toEqual(['—', '1,773.00', '1,073.60'])
    expect(grid.textContent).toMatch(/Products with no price in this list: 1\. Their sales \(AZN\s243\.00\) are not in the cost and income totals\./)
    expect(screen.getByText('Compared with: Cost')).toBeTruthy()
    expect(screen.getByText('Amounts are without VAT')).toBeTruthy()
  })

  it('says nothing about VAT to a company without it', async () => {
    stub(() => report({ showVat: false }))
    show()
    await table()

    expect(screen.queryByText('Amounts are without VAT')).toBeNull()
  })

  it('offers only the price lists in the company currency, also while the next report is read', async () => {
    stub()
    show()
    await table()
    const compare = screen.getByRole('combobox', { name: /Compare with/ }) as HTMLSelectElement
    const offered = () => [...compare.options].map((option) => option.textContent)
    await waitFor(() => expect(offered()).toContain('Maya'))
    expect(offered()).toEqual(['Cost', 'Maya'])

    fireEvent.change(compare, { target: { value: 'l-1' } })
    // The report for the list is not here yet: the choice must not disappear with the old one.
    expect(screen.queryByRole('table')).toBeNull()
    expect(compare.value).toBe('l-1')
    expect(offered()).toEqual(['Cost', 'Maya'])
    await table()
  })

  it('compares with a price list, and the downloads ask for what is on screen', async () => {
    const server = stub((url) =>
      report(url.searchParams.has('priceListId') ? { priceListId: 'l-1', priceListName: 'Maya' } : {}),
    )
    show()
    await table()

    fireEvent.change(screen.getByLabelText('Compare with'), { target: { value: 'l-1' } })

    await screen.findByText('Compared with: Maya')
    expect(server.last().get('priceListId')).toBe('l-1')
    expect(screen.getByText(en['reports.income.formulaList'])).toBeTruthy()
    expect(screen.getByRole('link', { name: 'XLSX' }).getAttribute('href')).toBe(
      '/api/reporting/income-by-product/export?from=2026-12-01&to=2026-12-23&priceListId=l-1&format=xlsx',
    )
  })

  it('asks the server once typing stops and says when nothing is found', async () => {
    const server = stub((url) => report(url.searchParams.has('search') ? { rows: [], rowCount: 0 } : {}))
    show()
    await table()
    const before = server.reports().length

    fireEvent.change(screen.getByLabelText('Find a product'), { target: { value: 'ab' } })
    fireEvent.change(screen.getByLabelText('Find a product'), { target: { value: 'abc ' } })

    await screen.findByText('No product with “abc” in its name, code or barcode.')
    expect(server.reports().length).toBe(before + 1)
    expect(server.last().get('search')).toBe('abc')
    fireEvent.click(screen.getByRole('button', { name: 'Clear the search' }))
    await table()
  })

  it('reads the next lines with the cursor, keeps the totals and says when the figures moved', async () => {
    stub((url) =>
      url.searchParams.has('cursor')
        ? report({ rows: [row('5', 'Wiper')], rowCount: 6, totals: { ...report().totals, income: '999.00' } })
        : report({ rowCount: 5, nextCursor: 'next' }),
    )
    show()
    const grid = await table()
    expect(within(grid).getByText('Total: whole report')).toBeTruthy()
    expect(screen.getByText('Showing 4 of 5')).toBeTruthy()
    expect(screen.queryByText(en['reports.product.changed'])).toBeNull()

    fireEvent.click(screen.getByRole('button', { name: 'Show 1 more line' }))

    await screen.findByText('Wiper')
    expect(screen.getByText(en['reports.product.changed'])).toBeTruthy()
    // The totals on screen stay the ones of the report as it was made.
    expect(texts(line(screen.getByRole('table'), 'Total: whole report')).at(-1)).toContain('456.40')
    expect(screen.queryByRole('button', { name: /more line/ })).toBeNull()
  })

  it('names and asks for one step of lines, also after the window is shown again', async () => {
    const server = stub((url) => {
      const limit = url.searchParams.get('limit')
      const next = url.searchParams.has('cursor')
      // The re-read answers one more line in all, which tells its answer from the one before it.
      return report({ rows: many(next ? 101 : 1, Number(limit ?? 100)), rowCount: limit === '200' ? 451 : 450, nextCursor: 'next' })
    })
    const view = show()
    fireEvent.click(await screen.findByRole('button', { name: 'Show 100 more lines' }))
    await screen.findByText('Showing 200 of 450')
    view.rerender(page(1))
    await screen.findByText('Showing 200 of 451')
    expect(server.last().get('limit')).toBe('200')

    const asked = server.reports().length
    fireEvent.click(screen.getByRole('button', { name: 'Show 100 more lines' }))
    await waitFor(() => expect(server.reports().length).toBe(asked + 1))
    expect(server.last().get('cursor')).toBe('next')
    expect(server.last().get('limit')).toBe('100')
  })

  it('reads a short report again as a whole page, so a new line is not cut off', async () => {
    const server = stub()
    const view = show()
    await table()
    const before = server.reports().length

    view.rerender(page(1))

    await waitFor(() => expect(server.reports().length).toBe(before + 1))
    expect(server.last().has('limit')).toBe(false)
  })

  it.each([
    ['a server that fails without a word', () => new Response('', { status: 500 })],
    [
      'no answer at all',
      () => {
        throw new TypeError('Failed to fetch')
      },
    ],
  ])('says in words why the report did not come: %s (GH #1475)', async (_, answer) => {
    stub(answer)
    show()

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toBe(en['reports.failed'].replace('{reason}', en['problem.noAnswer']) + en['journal.retry'])
  })

  it('keeps the words of a server that says why', async () => {
    const refusal = { title: 'The period is too long.', code: 'reporting.period_invalid' }
    stub(() => new Response(JSON.stringify(refusal), { status: 400, headers: { 'Content-Type': 'application/problem+json' } }))
    show()

    expect((await screen.findByRole('alert')).textContent).toContain('The period is too long.')
  })

  it('asks for the chosen warehouse, on screen and in the downloads', async () => {
    const server = stub()
    show()
    await table()
    await screen.findByRole('option', { name: 'Main' })

    fireEvent.change(screen.getByLabelText('Warehouse'), { target: { value: 'w-1' } })

    await waitFor(() => expect(server.last().get('warehouseId')).toBe('w-1'))
    await table()
    expect(screen.getByRole('link', { name: 'XLSX' }).getAttribute('href')).toBe(
      '/api/reporting/income-by-product/export?from=2026-12-01&to=2026-12-23&warehouseId=w-1&format=xlsx',
    )
  })

  it('hides the downloads from a member without the export right', async () => {
    session.permissions = ['reporting.sales', 'inventory.cost.read']
    stub()
    show()
    await table()

    expect(screen.queryByRole('link', { name: 'XLSX' })).toBeNull()
  })

  it('tells the phone layout where each figure goes and leaves out what a line does not have', async () => {
    stub()
    show()
    const grid = await table()
    const cells = [...line(grid, 'Shock absorber').children].map((cell) => [
      cell.getAttribute('data-card'),
      cell.getAttribute('data-label'),
      cell.hasAttribute('data-empty'),
    ])

    expect(cells).toEqual([
      ['title', null, false],
      [null, '', false],
      [null, '', true],
      [null, '', false],
      [null, 'Sales amount', false],
      [null, 'Cost amount', true],
      ['aside', null, false],
    ])
  })

  it('shows a negative quantity in red, on a line and in the total, as drawn', async () => {
    const returned = row('5', 'Wiper', { quantity: '-2.000000', sales: '-18.00', cost: '-11.00', income: '-7.00' })
    const totals = { ...report().totals, unit: 'C62', quantity: '-2.000000' }
    stub(() => report({ rows: [returned], rowCount: 1, totals }))
    show()
    const grid = await table()

    expect(line(grid, 'Wiper').children[3].className).toBe('negative')
    expect(grid.tFoot!.rows[0].children[3].className).toBe('negative')
  })
})
