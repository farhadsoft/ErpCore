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
    { id: 'i-7', kind: 'invoice', number: 'INV/2026/000007', issueDate: '2026-12-05', customerId: 'c-1', buyerName: 'Alıcı MMC' },
    { id: 'n-2', kind: 'credit_note', number: 'CN/2026/000002', issueDate: '2026-12-06', customerId: 'c-1', buyerName: 'Alıcı MMC' },
  ],
}

const names: Record<string, string> = { 'c-1': 'Alıcı MMC', 'c-2': 'Bakı Market', 's-1': 'Təchizatçı ASC', 'p-1': 'Süd 1 L' }

function stubApi() {
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const path = new URL(String(input), window.location.origin).pathname
      if (path === '/api/search') return json(200, hits)
      if (isEmployeeList(path)) return json(200, OWN_EMPLOYEES)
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
const answer = (name: string) => fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name }))

describe('Opening a search hit (ERPCO-254)', () => {
  beforeEach(() => {
    resetUnsavedChanges()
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

  it('opens a second record of the same kind in place of the first', async () => {
    await choose(/^Alıcı MMC/)
    expect((await nameField()).value).toBe('Alıcı MMC')

    await choose(/Bakı Market/)

    await waitFor(async () => expect((await nameField()).value).toBe('Bakı Market'))
  })

  it('keeps the opened record through its own menu item and through other screens (GH #477)', async () => {
    await choose(/INV\/2026\/000007/)
    await screen.findByRole('heading', { name: 'Qaimə INV/2026/000007' })

    click('Satış sənədləri')
    expect(screen.getByRole('heading', { name: 'Qaimə INV/2026/000007' })).toBeTruthy()

    click('Qaytarmalar')
    expect(screen.queryByRole('heading', { name: 'Qaimə INV/2026/000007' })).toBeNull()
    click('Satış sənədləri')
    expect(screen.getByRole('heading', { name: 'Qaimə INV/2026/000007' })).toBeTruthy()
  })

  it('asks over the window a hit would replace, and only over that one (GH #477)', async () => {
    fireEvent.click(await screen.findByRole('button', { name: 'Yarat' }))
    await screen.findByRole('heading', { name: 'Yeni qaimə' })
    fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 1' }), { target: { value: '9' } })

    // A hit of another window leaves the invoice alone.
    await choose(/^Alıcı MMC/)
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect((await nameField()).value).toBe('Alıcı MMC')

    // A hit of the invoice's own window shows that window, then asks.
    await choose(/INV\/2026\/000007/)
    answer('Qal')
    expect(screen.getByRole('heading', { name: 'Yeni qaimə' })).toBeTruthy()
    expect(screen.getByRole<HTMLInputElement>('textbox', { name: 'Miqdar 1' }).value).toBe('9')
  })

  it('asks before it replaces unsaved work, even on the screen that is already open', async () => {
    fireEvent.click(await screen.findByRole('button', { name: 'Yarat' }))
    const quantity = () => screen.getByRole<HTMLInputElement>('textbox', { name: 'Miqdar 1' })
    await screen.findByRole('heading', { name: 'Yeni qaimə' })
    fireEvent.change(quantity(), { target: { value: '9' } })

    await choose(/INV\/2026\/000007/)
    expect(screen.getByRole('alertdialog').textContent).toContain(az['form.leave.confirm'])
    answer('Qal')
    expect(quantity().value).toBe('9')

    await choose(/INV\/2026\/000007/)
    answer('Çıx')

    expect(await screen.findByRole('heading', { name: 'Qaimə INV/2026/000007' })).toBeTruthy()
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })
})
