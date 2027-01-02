import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { readFileSync } from 'node:fs'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import en from '../locales/en.json'
import { ReportsPage } from './ReportsPage'

vi.setConfig({ testTimeout: 15_000 })

/* GH #768: the reports are filtered by picking a product or a customer, the way a document picks them. */

const api = vi.hoisted(() => ({ listRecords: vi.fn() }))

vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { tenantId: 't-a', permissions: ['*'] } }) }))
vi.mock('../metadata/references', () => ({
  getDefinitionCached: async (_tenant: string, entity: string) => ({
    name: entity,
    label: { en: entity },
    fields: [
      { name: 'code', type: 'string', required: true, label: { en: 'Code' } },
      { name: 'name', type: 'string', required: true, label: { en: 'Name' } },
    ],
  }),
}))
vi.mock('../metadata/api', async (original) => ({ ...(await original<object>()), ...api }))

const record = (id: string, code: string, name: string) => ({ id, version: 1, data: { code, name } })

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

const salesBody = {
  groupBy: 'customer',
  rows: [{ key: '1', label: 'Demo MMC', net: '1.00', vat: '0.18', gross: '1.18', quantity: '1' }],
  totals: { net: '1.00', vat: '0.18', gross: '1.18', quantity: '1' },
  reconciliation,
}
const stockBody = {
  groupBy: 'warehouse',
  rows: [{ warehouseId: 'w', warehouseName: 'Main', productId: 'p-1', productName: 'Alma', quantity: '1', value: '1.00' }],
  groups: [{ id: 'w', name: 'Main', quantity: '1', value: '1.00' }],
  totalQuantity: '1',
  totalValue: '1.00',
  nextCursor: null,
  reconciliation,
}
const receivablesBody = {
  rows: [],
  oldAdvances: { total: '0.00', rows: [] },
  totals: { current: '0', days1To30: '0', days31To60: '0', days61To90: '0', over90: '0', creditBalance: '0', total: '0' },
  reconciliation,
}

/** Answers the reports and the catalog trees; keeps the query of every report request, per report. */
function stubApi() {
  const asked: Record<'sales' | 'stock' | 'receivables', URLSearchParams[]> = { sales: [], stock: [], receivables: [] }
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost')
      const json = (body: unknown) => new Response(JSON.stringify(body), { status: 200 })
      const [, , , report] = url.pathname.split('/')
      if (url.pathname === '/api/inventory/warehouses') return json([])
      if (url.pathname === '/api/catalog/product-groups') return json([{ id: 'g-1', parentId: null, name: 'Fruit', version: 1 }])
      if (url.pathname === '/api/parties/groups') return json([])
      if (url.pathname.startsWith('/api/reporting/') && report in asked) {
        asked[report as keyof typeof asked].push(url.searchParams)
        return json({ sales: salesBody, stock: stockBody, receivables: receivablesBody }[report as 'sales'])
      }
      return new Response('{}', { status: 500 })
    }),
  )
  return asked
}

beforeEach(() => {
  api.listRecords.mockResolvedValue({ items: [record('p-1', 'A-1', 'Alma'), record('p-2', 'A-2', 'Armud')], nextCursor: null })
})

afterEach(() => {
  cleanup()
  vi.clearAllMocks()
  vi.unstubAllGlobals()
  localStorage.clear()
})

function open(initialTab: 'sales' | 'stock' | 'receivables') {
  return render(
    <IntlProvider locale="en" messages={en} defaultLocale="en">
      <ReportsPage initialTab={initialTab} userId="u-1" tenantId="t-1" />
    </IntlProvider>,
  )
}

const last = (queries: URLSearchParams[]) => Object.fromEntries(queries.at(-1) ?? [])

/** Types in a field, waits for the quick matches and chooses one by its name. */
async function pickByTyping(name: string, text: string, option: string) {
  fireEvent.change(screen.getByRole('combobox', { name }), { target: { value: text } })
  const list = await screen.findByRole('listbox', { name })
  fireEvent.click(within(list).getByRole('option', { name: option }))
}

async function stockDialog() {
  fireEvent.click(screen.getByRole('button', { name: en['reports.stock.settings'] }))
  return screen.findByRole('dialog')
}

const generate = (dialog: HTMLElement) => fireEvent.click(within(dialog).getByRole('button', { name: new RegExp(en['reports.stock.generate']) }))

describe('the stock report: product by name or by picking', () => {
  it('offers quick matches after two characters and puts the chosen name into the filter', async () => {
    const asked = stubApi()
    open('stock')
    await screen.findByRole('table')
    const dialog = await stockDialog()

    await pickByTyping(en['reports.stock.product'], 'Al', 'Alma')
    expect(api.listRecords).toHaveBeenCalledWith('product', expect.objectContaining({ q: 'Al' }))
    expect((within(dialog).getByRole('combobox', { name: en['reports.stock.product'] }) as HTMLInputElement).value).toBe('Alma')

    generate(dialog)
    await waitFor(() => expect(last(asked.stock).product).toBe('Alma'))
  })

  it('keeps typed text as it was typed when nothing is chosen', async () => {
    const asked = stubApi()
    open('stock')
    await screen.findByRole('table')
    const dialog = await stockDialog()

    fireEvent.change(within(dialog).getByRole('combobox', { name: en['reports.stock.product'] }), { target: { value: 'Al' } })
    await screen.findByRole('listbox', { name: en['reports.stock.product'] })
    generate(dialog)

    await waitFor(() => expect(last(asked.stock).product).toBe('Al'))
  })

  it('lets typing replace a name that was chosen, and the field then holds what was typed', async () => {
    const asked = stubApi()
    open('stock')
    await screen.findByRole('table')
    const dialog = await stockDialog()
    await pickByTyping(en['reports.stock.product'], 'Al', 'Alma')

    fireEvent.change(within(dialog).getByRole('combobox', { name: en['reports.stock.product'] }), { target: { value: 'Arm' } })
    generate(dialog)

    await waitFor(() => expect(last(asked.stock).product).toBe('Arm'))
  })

  it('opens the catalog window with the group tree and fills the field from it', async () => {
    const asked = stubApi()
    open('stock')
    await screen.findByRole('table')
    const dialog = await stockDialog()

    fireEvent.click(within(dialog).getByRole('button', { name: `${en['reports.stock.product']}: choose from the list` }))
    const window = await screen.findByRole('dialog', { name: `${en['reports.stock.product']}: select` })
    expect(await within(window).findByText('Fruit')).toBeTruthy()
    fireEvent.doubleClick(await within(window).findByRole('row', { name: /Armud/ }))

    await waitFor(() => expect(screen.queryByRole('dialog', { name: /: select$/ })).toBeNull())
    expect((within(dialog).getByRole('combobox', { name: en['reports.stock.product'] }) as HTMLInputElement).value).toBe('Armud')
    generate(dialog)
    await waitFor(() => expect(last(asked.stock).product).toBe('Armud'))
  })

  it('shows the key of the submit button as text', async () => {
    stubApi()
    open('stock')
    await screen.findByRole('table')
    const dialog = await stockDialog()
    const submit = within(dialog).getByRole('button', { name: new RegExp(en['reports.stock.generate']) })
    expect(submit.getAttribute('type')).toBe('submit')
    expect(submit.querySelector('kbd')?.textContent).toBe('Enter')
  })
})

describe('the sales report: customer and product', () => {
  it('sends the picked ids, and the downloads carry the same ones', async () => {
    const asked = stubApi()
    open('sales')
    await screen.findByRole('table')
    expect(last(asked.sales)).not.toHaveProperty('productId')
    expect(last(asked.sales)).not.toHaveProperty('customerId')

    await pickByTyping(en['reports.filter.product'], 'Al', 'Alma')
    await waitFor(() => expect(last(asked.sales).productId).toBe('p-1'))
    await pickByTyping(en['reports.filter.customer'], 'Al', 'Armud')
    await waitFor(() => expect(last(asked.sales).customerId).toBe('p-2'))

    for (const format of ['CSV', 'XLSX']) {
      const link = new URL((await screen.findByRole('link', { name: format })).getAttribute('href')!, 'http://localhost')
      expect(link.pathname).toBe('/api/reporting/sales/export')
      expect(link.searchParams.get('productId')).toBe('p-1')
      expect(link.searchParams.get('customerId')).toBe('p-2')
    }
    expect(await screen.findByText(`Product: Alma`)).toBeTruthy()
    expect(await screen.findByText(`Customer: Armud`)).toBeTruthy()
  })

  it('sends nothing for text that was typed and not chosen', async () => {
    const asked = stubApi()
    open('sales')
    await screen.findByRole('table')

    fireEvent.change(screen.getByRole('combobox', { name: en['reports.filter.product'] }), { target: { value: 'Al' } })
    await screen.findByRole('listbox', { name: en['reports.filter.product'] })
    fireEvent.click(screen.getByRole('button', { name: new RegExp(`^${en['reports.generate']}`) }))

    await waitFor(() => expect(asked.sales.length).toBeGreaterThan(1))
    expect(last(asked.sales)).not.toHaveProperty('productId')
  })
})

describe('the receivables report: customer', () => {
  it('sends the picked customer to the report and to its downloads', async () => {
    const asked = stubApi()
    open('receivables')
    await waitFor(() => expect(asked.receivables.length).toBeGreaterThan(0))
    expect(last(asked.receivables)).not.toHaveProperty('customerId')

    await pickByTyping(en['reports.filter.customer'], 'Al', 'Alma')
    await waitFor(() => expect(last(asked.receivables).customerId).toBe('p-1'))
    const link = new URL((await screen.findByRole('link', { name: 'CSV' })).getAttribute('href')!, 'http://localhost')
    expect(link.pathname).toBe('/api/reporting/receivables/export')
    expect(link.searchParams.get('customerId')).toBe('p-1')
  })
})

describe('the submit button of a dialog', () => {
  it('has a key box that is not painted over by the button', () => {
    const css = readFileSync('src/styles/dialog.css', 'utf8')
    const rule = css.match(/\.dialog-body \.modal-actions button\[type='submit'\] kbd \{([^}]*)\}/)?.[1] ?? ''
    expect(rule).toContain('background: transparent')
    expect(rule).toContain('color: inherit')
  })
})
