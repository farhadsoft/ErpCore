import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from './App'
import { LocaleProvider } from './i18n/LocaleProvider'
import az from './locales/az.json'
import en from './locales/en.json'
import { sellingCompany } from './testingSold'

/*
 * The layer-1 shell (PR A): the section bar, the sub-menu, the top bar and the screen each live item opens. The pages are
 * stubs here, so these tests pin the shell's wiring only; each page has its own tests.
 */

vi.mock('./auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({ user: { userId: 'u-1', email: 'admin@demo.example.com', tenantId: 't-a', permissions: ['*'] } }),
}))
vi.mock('./auth/TenantSwitcher', () => ({ TenantSwitcher: () => null }))
vi.mock('./pages/DashboardPage', () => ({ DashboardPage: () => <p>page:dashboard</p> }))
vi.mock('./pages/HomePage', () => ({ HomePage: () => <p>page:home</p> }))
vi.mock('./documents/SalesDocuments', () => ({
  SalesDocuments: ({ kind }: { kind: string }) => <p>page:documents:{kind}</p>,
}))
vi.mock('./journal/RegisterJournals', () => ({
  OrdersJournal: () => <p>page:journal:orders</p>,
  PaymentsJournal: () => <p>page:journal:payments</p>,
  MovementsJournal: () => <p>page:journal:movements</p>,
}))
vi.mock('./journal/StockDocumentsJournal', () => ({
  StockDocumentsJournal: ({ kind }: { kind: string }) => <p>page:journal:stock:{kind}</p>,
}))
vi.mock('./journal/CountsJournal', () => ({
  CountsJournal: () => <p>page:journal:counts</p>,
}))
vi.mock('./journal/CatalogJournals', () => ({
  WarehousesJournal: () => <p>page:journal:warehouses</p>,
  UnitsJournal: () => <p>page:journal:units</p>,
  VatRatesJournal: () => <p>page:journal:vatRates</p>,
  PriceListsJournal: () => <p>page:journal:priceLists</p>,
}))
vi.mock('./pages/EntityPage', () => ({ EntityPage: ({ entity }: { entity: string }) => <p>page:entity:{entity}</p> }))
vi.mock('./ledger/TrialBalance', () => ({ TrialBalance: () => <p>page:trial-balance</p> }))
vi.mock('./pages/ReportsPage', () => ({
  ReportsPage: ({ initialTab, userId, tenantId }: { initialTab?: string; userId?: string; tenantId?: string }) => (
    <>
      <p>page:reports:{initialTab}</p>
      <p>
        reports-owner:{userId}:{tenantId}
      </p>
    </>
  ),
}))
vi.mock('./pages/StudioPage', () => ({ StudioPage: ({ entity }: { entity: string }) => <p>page:studio:{entity}</p> }))

function memoryStorage(): Storage {
  const items = new Map<string, string>()
  return {
    get length() {
      return items.size
    },
    clear: () => items.clear(),
    getItem: (key) => items.get(key) ?? null,
    key: (index) => [...items.keys()][index] ?? null,
    removeItem: (key) => void items.delete(key),
    setItem: (key, value) => void items.set(key, String(value)),
  }
}

/** What `main` shows: the windows in the background stay mounted, hidden (GH #477). */
const onScreen = () =>
  [...screen.getByRole('main').children]
    .filter((child) => !child.hasAttribute('hidden'))
    .map((child) => child.textContent)
    .join('')

function renderApp(locale: 'az' | 'en' = 'az') {
  return render(
    <LocaleProvider initialLocale={locale} initialMessages={locale === 'az' ? { ...en, ...az } : en} storage={memoryStorage()}>
      <App />
    </LocaleProvider>,
  )
}

describe('App shell (GH #213 PR A)', () => {
  beforeEach(() => {
    sellingCompany()
    vi.stubGlobal(
      'matchMedia',
      () => ({ matches: false, addEventListener: vi.fn(), removeEventListener: vi.fn(), addListener: vi.fn(), removeListener: vi.fn() }),
    )
  })
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('lands on Satış > Satış sənədləri after login', () => {
    renderApp()

    expect(screen.getByRole('button', { name: 'Satış' }).getAttribute('aria-current')).toBe('page')
    expect(screen.getByRole('button', { name: 'Satış sənədləri' }).getAttribute('aria-current')).toBe('page')
    expect(screen.getByText('page:documents:invoice')).toBeTruthy()
  })

  it('has no Entity dropdown in the top bar', () => {
    renderApp()

    expect(screen.queryByLabelText('Entity')).toBeNull()
    // The search box is the bar's only combobox.
    expect(screen.getAllByRole('combobox')).toEqual([screen.getByRole('combobox', { name: az['nav.searchLabel'] })])
  })

  it('opens the first live item of a section on a click, and shows that section\'s sub-menu', () => {
    renderApp()

    fireEvent.click(screen.getByRole('button', { name: 'Alış' }))
    // Alış > Sənədlər is all soon; the first live item is Təchizatçılar.
    expect(screen.getByText('page:entity:supplier')).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Təchizatçılar' }).getAttribute('aria-current')).toBe('page')
    expect(screen.queryByRole('button', { name: 'Satış sənədləri' })).toBeNull()

    fireEvent.click(screen.getByRole('button', { name: 'Hesabatlar' }))
    expect(screen.getByText('page:reports:sales')).toBeTruthy()
    // The stock report remembers its settings for this user in this company.
    expect(screen.getByText('reports-owner:u-1:t-a')).toBeTruthy()
  })

  it('opens a report tab directly from its item (initialTab) and remounts for another item', () => {
    renderApp()

    fireEvent.click(screen.getByRole('button', { name: 'Hesabatlar' }))
    fireEvent.click(screen.getByRole('button', { name: 'Debitor borcları' }))
    expect(screen.getByText('page:reports:receivables')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Anbar qalıqları' }))
    expect(screen.getByText('page:reports:stock')).toBeTruthy()
  })

  it('opens the catalog journals from the sub-menu and the studio from Tənzimləmələr', () => {
    renderApp()

    fireEvent.click(screen.getByRole('button', { name: 'Məhsullar' }))
    expect(screen.getByText('page:entity:product')).toBeTruthy()

    fireEvent.click(screen.getByRole('button', { name: 'Tənzimləmələr' }))
    expect(screen.getByText('page:studio:customer')).toBeTruthy()
  })

  it('has no section and no item without a screen (GH #883)', () => {
    renderApp()

    fireEvent.click(screen.getByRole('button', { name: 'Pul vəsaitləri' }))
    expect(screen.getByRole('button', { name: 'Xərclər' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Bank çıxarışları' })).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: 'Alış' }))
    expect(screen.queryByRole('button', { name: 'Alış sənədləri' })).toBeNull()
  })

  it('opens a screen from every item of every section, and none says "coming soon" (GH #883)', () => {
    renderApp()
    const sections = within(screen.getByRole('navigation', { name: az['nav.sections'] }))

    for (const section of sections.getAllByRole('button').slice(1)) {
      fireEvent.click(section)
      const items = within(screen.getByRole('navigation', { name: az['nav.submenu'] })).getAllByRole('button')
      for (const item of items) {
        fireEvent.click(item)
        expect(item.getAttribute('aria-current'), item.textContent!).toBe('page')
        expect(onScreen(), item.textContent!).not.toBe('')
        expect(screen.queryByText('page:home'), item.textContent!).toBeNull()
        expect(document.body.innerHTML, item.textContent!).not.toMatch(/Tezliklə|Coming soon/i)
      }
    }
    // It opens every screen: over a second alone, and past the 5 s default while the whole suite runs.
  }, 20_000)

  it.each([
    ['Satış', 'Müştəri sifarişləri', 'orders'],
    ['Satış', 'Ödəniş qəbzləri', 'payments'],
    ['Satış', 'Qiymət növləri', 'priceLists'],
    ['Anbar', 'Anbarlar', 'warehouses'],
    ['Anbar', 'İnventarizasiya', 'counts'],
    ['Anbar', 'Anbar hərəkətləri', 'movements'],
    ['Anbar', 'Ölçü vahidləri', 'units'],
    ['Tənzimləmələr', 'ƏDV dərəcələri', 'vatRates'],
  ])('opens the journal of %s > %s (ERPCO-247)', (section, item, journal) => {
    renderApp()
    fireEvent.click(screen.getByRole('button', { name: section }))

    fireEvent.click(screen.getByRole('button', { name: item }))

    expect(onScreen()).toBe(`page:journal:${journal}`)
    expect(screen.getByRole('button', { name: item }).getAttribute('aria-current')).toBe('page')
  })

  it.each([
    ['Mədaxil', 'receipt'],
    ['Məxaric', 'issue'],
    ['Anbarlar arası yerdəyişmə', 'transfer'],
  ])('opens the %s journal from the Anbar section (GH #772)', (item, kind) => {
    renderApp()
    fireEvent.click(screen.getByRole('button', { name: 'Anbar' }))

    fireEvent.click(screen.getByRole('button', { name: item }))

    expect(onScreen()).toBe(`page:journal:stock:${kind}`)
    expect(screen.getByRole('button', { name: item }).getAttribute('aria-current')).toBe('page')
  })

  it('opens the trial balance from the reports section (ERPCO-253)', () => {
    renderApp()
    fireEvent.click(screen.getByRole('button', { name: 'Hesabatlar' }))

    fireEvent.click(screen.getByRole('button', { name: 'Dövriyyə-qalıq cədvəli' }))

    expect(onScreen()).toBe('page:trial-balance')
  })

  it('opens Home from the product name and marks it as current', () => {
    renderApp('en')

    fireEvent.click(screen.getByRole('button', { name: 'ErpCore home' }))

    expect(screen.getByText('page:home')).toBeTruthy()
    expect(screen.getByRole('navigation', { name: 'Sections' }).querySelector('[aria-current]')?.textContent).toBe('Home')
    expect(screen.queryByRole('navigation', { name: 'Section menu' })).toBeNull()
  })

  it('opens the figures from Hesabatlar > Əsas göstəricilər', () => {
    renderApp()
    fireEvent.click(screen.getByRole('button', { name: 'Hesabatlar' }))

    fireEvent.click(screen.getByRole('button', { name: az['nav.item.dashboard'] }))

    expect(onScreen()).toBe('page:dashboard')
  })

  it('shows the search box and the language switch', () => {
    renderApp()

    expect(screen.getByRole('combobox', { name: 'Axtarış' }).getAttribute('aria-disabled')).toBeNull()
    expect(screen.getByRole('radiogroup', { name: 'Dil' })).toBeTruthy()
  })
})
