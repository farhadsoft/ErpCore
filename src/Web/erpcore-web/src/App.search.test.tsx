import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from './App'
import { json, stored } from './documents/testing'
import { LocaleProvider } from './i18n/LocaleProvider'
import az from './locales/az.json'
import en from './locales/en.json'
import { resetUnsavedChanges } from './unsaved'
import { isEmployeeList, OWN_EMPLOYEES } from './employees/testing'

// This file renders the whole shell, which takes 0.3 to 1.7 s a test alone and several times that on a machine busy with other work;
// the default 5 s limit then cut off tests that were only slow, not stuck. Only the files that do this say so.
vi.setConfig({ testTimeout: 15_000 })

/*
 * A search hit opens its record. The shell, the catalog page and the document form are the real ones; only the API is
 * stubbed.
 */

vi.mock('./auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({ user: { userId: 'u-1', email: 'admin@demo.example.com', tenantId: 't-a', permissions: ['*'] } }),
}))
vi.mock('./auth/TenantSwitcher', () => ({ TenantSwitcher: () => null }))
vi.mock('./pages/DashboardPage', () => ({ DashboardPage: () => <p>page:dashboard</p> }))

const party = (id: string, name: string) => ({ id, name, taxId: null, isActive: true })

const hits = {
  query: 'x',
  customers: [party('c-1', 'Alıcı MMC'), party('c-2', 'Bakı Market')],
  suppliers: [party('s-1', 'Təchizatçı ASC')],
  products: [{ id: 'p-1', code: 'SUD-1', name: 'Süd 1 L', isActive: true }],
  documents: [
    { id: 'i-7', kind: 'invoice', number: 'INV/2026/000007', date: '2026-12-05', name: 'Alıcı MMC', reference: null },
    { id: 'n-2', kind: 'credit_note', number: 'CN/2026/000002', date: '2026-12-06', name: 'Alıcı MMC', reference: null },
    { id: 'pd-7', kind: 'price_document', number: 'PR-000007', date: '2026-12-07', name: null, reference: null },
    ...['order', 'receipt', 'issue', 'transfer', 'opening', 'count'].map((kind) => ({
      id: `d-${kind}`,
      kind,
      number: `HIT-${kind}`,
      date: '2026-12-07',
      name: null,
      reference: null,
    })),
  ],
  more: [],
}

const priceDocument = {
  id: 'pd-7',
  number: 'PR-000007',
  documentDate: '2026-12-07',
  status: 'posted',
  comment: null,
  createdBy: 'u-1',
  zeroPricesOff: true,
  version: 2,
  lists: [{ priceListId: 'retail', name: 'Satış', position: 0 }],
  lines: [{ productId: 'p-1', code: 'SUD-1', name: 'Süd 1 L', unitCode: 'PCS', cells: [{ priceListId: 'retail', newUnitPrice: '12' }] }],
}

const names: Record<string, string> = { 'c-1': 'Alıcı MMC', 'c-2': 'Bakı Market', 's-1': 'Təchizatçı ASC', 'p-1': 'Süd 1 L' }

// The kinds with more hits than the answer shows.
let more: string[] = []

function stubApi() {
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const path = new URL(String(input), window.location.origin).pathname
      if (path === '/api/search') return json(200, { ...hits, more })
      // Which record was asked for is all these hits are about; its form says it was not found.
      if (/^\/api\/(sales\/orders|inventory\/documents|inventory\/counts)\/d-/.test(path)) return json(404, {})
      if (isEmployeeList(path)) return json(200, OWN_EMPLOYEES)
      if (path === '/api/catalog/price-setting/documents/pd-7') return json(200, priceDocument)
      if (path === '/api/payments/receivables/i-7')
        return json(200, { invoiceId: 'i-7', gross: '236.00', credited: '0.00', paid: '0.00', outstanding: '236.00', currency: 'AZN' })
      if (path === '/api/sales/invoices/i-7') return json(200, stored({ id: 'i-7', status: 'posted', number: 'INV/2026/000007' }))
      if (path === '/api/sales/invoices/n-2') {
        return json(200, stored({ id: 'n-2', kind: 'credit_note', status: 'posted', number: 'CN/2026/000002' }))
      }
      const definition = /\/api\/metadata\/entities\/(\w+)$/.exec(path)
      if (definition) {
        return json(200, {
          name: definition[1],
          label: { en: definition[1] },
          fields: [{ name: 'name', type: 'string', label: { en: 'Name', az: 'Ad' } }],
        })
      }
      const record = /\/api\/metadata\/records\/\w+\/([\w-]+)$/.exec(path)
      if (record) return json(200, { id: record[1], version: 1, data: { name: names[record[1]] } })
      if (path.startsWith('/api/metadata/records/')) return json(200, { items: [], nextCursor: null })
      // The journals and the warehouse list answer plain arrays.
      return json(200, [])
    }),
  )
}

const searchBox = () => screen.getByRole('combobox', { name: az['nav.searchLabel'] })

async function choose(name: RegExp) {
  fireEvent.change(searchBox(), { target: { value: 'x' } })
  fireEvent.click(await screen.findByRole('option', { name }))
}

const current = (name: string) => screen.getByRole('button', { name }).getAttribute('aria-current')
const nameField = () => screen.findByRole<HTMLInputElement>('textbox', { name: /^Ad/ })
const click = (name: string) => fireEvent.click(screen.getByRole('button', { name }))

describe('Opening a search hit (ERPCO-254)', () => {
  beforeEach(() => {
    resetUnsavedChanges()
    more = []
    stubApi()
    vi.stubGlobal(
      'matchMedia',
      () => ({ matches: false, addEventListener: vi.fn(), removeEventListener: vi.fn(), addListener: vi.fn(), removeListener: vi.fn() }),
    )
    render(
      <LocaleProvider initialLocale="az" initialMessages={{ ...en, ...az }}>
        <App />
      </LocaleProvider>,
    )
  })
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it.each([
    ['customer', /^Alıcı MMC/, 'nav.section.sales', 'Müştərilər', 'Alıcı MMC'],
    ['supplier', /Təchizatçı ASC/, 'nav.section.purchases', 'Təchizatçılar', 'Təchizatçı ASC'],
    ['product', /Süd 1 L/, 'nav.section.warehouse', 'Məhsullar', 'Süd 1 L'],
  ] as const)('opens a %s in its section, on its own form', async (_, hit, section, item, value) => {
    await choose(hit)

    expect((await nameField()).value).toBe(value)
    expect(current(az[section])).toBe('page')
    expect(current(item)).toBe('page')
  })

  it.each([
    [/INV\/2026\/000007/, 'Satış sənədləri', 'Qaimə INV/2026/000007'],
    [/CN\/2026\/000002/, 'Qaytarmalar', 'Kredit qaiməsi CN/2026/000002'],
  ])('opens the document %s', async (hit, item, title) => {
    await choose(hit)

    expect(await screen.findByRole('heading', { name: title })).toBeTruthy()
    expect(current(az['nav.section.sales'])).toBe('page')
    expect(current(item)).toBe('page')
  })

  it.each([
    ['invoice', 'Satış sənədləri'],
    ['credit_note', 'Qaytarmalar'],
  ])('opens the list, and no new document, from "all in the list" of the %s hits', async (kind, item) => {
    more = [kind]

    await choose(new RegExp(`^${az['search.all']}$`))

    expect(await screen.findByRole('button', { name: 'Yarat' })).toBeTruthy()
    expect(current(item)).toBe('page')
    expect(screen.queryByRole('heading', { name: 'Yeni qaimə' })).toBeNull()
  })

  it.each([
    ['order', '/api/sales/orders/d-order', 'nav.item.customerOrders'],
    ['receipt', '/api/inventory/documents/d-receipt', 'nav.item.goodsReceipt'],
    ['issue', '/api/inventory/documents/d-issue', 'nav.item.goodsIssue'],
    ['transfer', '/api/inventory/documents/d-transfer', 'nav.item.transfer'],
    ['opening', '/api/inventory/documents/d-opening', 'nav.item.openingStock'],
    ['count', '/api/inventory/counts/d-count', 'nav.item.stocktaking'],
  ] as const)('opens the %s of a hit in a window of its own (decision 175)', async (kind, path, item) => {
    await choose(new RegExp(`HIT-${kind}`))

    await waitFor(() =>
      expect(vi.mocked(fetch).mock.calls.map(([input]) => new URL(String(input), window.location.origin).pathname)).toContain(path),
    )
    expect(current(az[item])).toBe('page')
  })

  it('opens a second record of the same kind beside the first (decision 175)', async () => {
    await choose(/^Alıcı MMC/)
    expect((await nameField()).value).toBe('Alıcı MMC')

    await choose(/Bakı Market/)

    await waitFor(async () => expect((await nameField()).value).toBe('Bakı Market'))
    fireEvent.click(tab('Alıcı MMC'))
    expect((await nameField()).value).toBe('Alıcı MMC')
  })

  // The start of the name only: a tab with unsaved work says so after it (GH #817).
  const tab = (name: string) =>
    within(screen.getByRole('navigation', { name: az['nav.windows'] })).getByRole('button', {
      name: new RegExp(`^${name} \\(açıq pəncərə`),
    })
  const quantity = () => screen.getByRole<HTMLInputElement>('textbox', { name: 'Miqdar 1' })

  async function writeNewInvoice() {
    fireEvent.click(await screen.findByRole('button', { name: 'Yarat' }))
    await screen.findByRole('heading', { name: 'Yeni qaimə' })
    fireEvent.change(quantity(), { target: { value: '9' } })
  }

  it('keeps a document hit in its own window, beside the list and through other screens (decision 175)', async () => {
    await choose(/INV\/2026\/000007/)
    await screen.findByRole('heading', { name: 'Qaimə INV/2026/000007' })

    click('Satış sənədləri')
    expect(screen.queryByRole('heading', { name: 'Qaimə INV/2026/000007' })).toBeNull()
    click('Qaytarmalar')
    fireEvent.click(tab('INV/2026/000007'))

    expect(screen.getByRole('heading', { name: 'Qaimə INV/2026/000007' })).toBeTruthy()
    expect(current('Satış sənədləri')).toBe('page')
  })

  it('keeps a price document hit in its own window too, beside the list (decision 175)', async () => {
    const heading = () => screen.queryByRole('heading', { name: /^Qiymətlərin təyin edilməsi PR-000007/ })

    await choose(/PR-000007/)
    await waitFor(() => expect(heading()).not.toBeNull())
    expect(current(az['nav.item.priceSetting'])).toBe('page')

    click(az['nav.item.priceSetting'])
    expect(heading()).toBeNull()
    fireEvent.click(tab('PR-000007'))
    expect(heading()).not.toBeNull()
  })

  it('opens a document hit beside a document being written, without a question (decision 175)', async () => {
    await writeNewInvoice()

    await choose(/INV\/2026\/000007/)

    expect(await screen.findByRole('heading', { name: 'Qaimə INV/2026/000007' })).toBeTruthy()
    expect(screen.queryByRole('alertdialog')).toBeNull()
    fireEvent.click(tab('Yeni qaimə'))
    expect(quantity().value).toBe('9')
  })

  it('opens another card beside one being written, without a question (decision 175)', async () => {
    await choose(/^Alıcı MMC/)
    fireEvent.change(await nameField(), { target: { value: 'Yarımçıq ad' } })

    await choose(/Bakı Market/)

    await waitFor(async () => expect((await nameField()).value).toBe('Bakı Market'))
    expect(screen.queryByRole('alertdialog')).toBeNull()
    fireEvent.click(tab('Alıcı MMC'))
    expect((await nameField()).value).toBe('Yarımçıq ad')
  })

  it('shows the card already open, with what was typed, when its hit is chosen again (decision 175)', async () => {
    await choose(/^Alıcı MMC/)
    fireEvent.change(await nameField(), { target: { value: 'Yarımçıq ad' } })
    await choose(/Bakı Market/)
    await waitFor(async () => expect((await nameField()).value).toBe('Bakı Market'))

    await choose(/^Alıcı MMC/)

    expect((await nameField()).value).toBe('Yarımçıq ad')
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })
})
