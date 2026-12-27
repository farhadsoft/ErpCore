import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import en from '../locales/en.json'
import type { ProductSalesReport, ProductSalesRow } from '../reporting/api'
import { SalesByProductPage } from './SalesByProductPage'

const session = vi.hoisted(() => ({ permissions: ['*'] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { permissions: session.permissions } }) }))

// The first test of a file loads the whole page: slow on a busy machine, not stuck (GH #809).
vi.setConfig({ testTimeout: 15_000 })

const row = (productId: string, name: string, over: Partial<ProductSalesRow> = {}): ProductSalesRow => ({
  productId,
  name,
  code: `K-${productId}`,
  unit: 'C62',
  quantity: '11.000000',
  net: '1386.00',
  vat: '249.48',
  gross: '1635.48',
  ...over,
})

const report = (over: Partial<ProductSalesReport> = {}): ProductSalesReport => ({
  from: '2026-12-01',
  to: '2026-12-23',
  currency: 'AZN',
  showVat: true,
  rows: [row('1', 'Battery'), row('2', 'Wiper', { quantity: '-2.000000', net: '-18.00', vat: '-3.24', gross: '-21.24' })],
  rowCount: 2,
  nextCursor: null,
  totals: { unit: null, quantity: null, net: '1368.00', vat: '246.24', gross: '1614.24' },
  reconciliation: null,
  ...over,
})

/** The report of a company that is no VAT payer: the server leaves out the amounts without VAT and the VAT. */
const plain = () =>
  report({
    showVat: false,
    rows: [row('1', 'Battery', { net: null, vat: null, gross: '1386.00' })],
    rowCount: 1,
    totals: { unit: 'C62', quantity: '11.000000', net: null, vat: null, gross: '1386.00' },
  })

/** Every address asked, and the report each of them gets. */
function stub(answer: (url: URL) => ProductSalesReport = () => report()) {
  const asked: URL[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost')
      asked.push(url)
      const bodies: Record<string, unknown> = {
        '/api/identity/company/calendar': { today: '2026-12-23' },
        '/api/inventory/warehouses': [{ id: 'w-1', name: 'Main' }],
      }
      const body = url.pathname === '/api/reporting/sales-by-product' ? answer(url) : (bodies[url.pathname] ?? [])
      return new Response(JSON.stringify(body), { status: 200 })
    }),
  )
  const reports = () => asked.filter((url) => url.pathname === '/api/reporting/sales-by-product')
  return { asked, reports, last: () => reports().at(-1)!.searchParams }
}

const show = () =>
  render(
    <IntlProvider locale="en" messages={en} defaultLocale="en">
      <SalesByProductPage />
    </IntlProvider>,
  )

const table = async () => (await screen.findByRole('table')) as HTMLTableElement
const line = (grid: HTMLElement, name: string) => within(grid).getByText(name).closest('tr')!
const texts = (tr: Element) => [...tr.children].map((cell) => cell.textContent)

describe('Sales by product', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    session.permissions = ['*']
  })

  it('says in words that the report is on its way (ERPCO-746)', async () => {
    vi.stubGlobal('fetch', vi.fn(() => new Promise<Response>(() => {})))
    show()

    expect((await screen.findByRole('status')).textContent).toBe(en['dashboard.loading'])
  })

  it('shows this month with the amount without VAT, the VAT and the total with it, and a return in red', async () => {
    const server = stub()
    show()
    const grid = await table()

    expect(server.last().get('from')).toBe('2026-12-01')
    expect(server.last().get('to')).toBe('2026-12-23')
    expect(texts(grid.tHead!.rows[0])).toEqual([
      'Product',
      'Code',
      'Unit',
      'Quantity',
      'Amount without VAT, AZN',
      'VAT',
      'Gross',
    ])
    expect(texts(line(grid, 'Battery')).slice(4)).toEqual(['1,386.00', '249.48', '1,635.48'])
    expect([...line(grid, 'Wiper').children].slice(3).map((cell) => cell.className)).toEqual(Array(4).fill('negative'))
    // Units that differ have no total quantity.
    expect(texts(grid.tFoot!.rows[0])).toEqual(['Total', '', '', '—', '1,368.00 AZN', '246.24', '1,614.24'])
    expect(screen.getByText('Amounts are without VAT')).toBeTruthy()
    // It needs no price list and compares with nothing.
    expect(server.asked.some((url) => url.pathname === '/api/catalog/price-lists')).toBe(false)
  })

  it('has one amount and no VAT words for a company that is no VAT payer', async () => {
    stub(plain)
    show()
    const grid = await table()

    expect(texts(grid.tHead!.rows[0])).toEqual(['Product', 'Code', 'Unit', 'Quantity', 'Amount, AZN'])
    expect(texts(line(grid, 'Battery')).at(-1)).toBe('1,386.00')
    expect(texts(grid.tFoot!.rows[0]).at(-1)).toBe('1,386.00 AZN')
    expect(screen.queryByText('Amounts are without VAT')).toBeNull()
  })

  it('asks for the chosen warehouse, on screen and in the downloads', async () => {
    const server = stub()
    show()
    await table()

    fireEvent.change(screen.getByLabelText('Warehouse'), { target: { value: 'w-1' } })
    await waitFor(() => expect(server.last().get('warehouseId')).toBe('w-1'))
    const csv = screen.getByRole('link', { name: 'CSV' })
    expect(csv.getAttribute('href')).toMatch(/^\/api\/reporting\/sales-by-product\/export\?/)
    expect(csv.getAttribute('href')).toContain('warehouseId=w-1')
  })

  it('says when there were no sales', async () => {
    stub(() => report({ rows: [], rowCount: 0, totals: { unit: null, quantity: null, net: '0.00', vat: '0.00', gross: '0.00' } }))
    show()

    expect(await screen.findByText('No sales in this period.')).toBeTruthy()
    expect(screen.queryByRole('table')).toBeNull()
  })
})
