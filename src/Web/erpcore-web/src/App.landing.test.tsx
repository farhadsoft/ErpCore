import { cleanup, render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import App from './App'
import { LocaleProvider } from './i18n/LocaleProvider'
import az from './locales/az.json'
import en from './locales/en.json'

/* GH #1005: the warehouse role may read customers, and signing in put it on them. The journals are stubs. */

vi.mock('./auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({
    user: {
      userId: 'u-1',
      email: 'anbar@demo.example.com',
      tenantId: 't-a',
      // The starter role "Warehouse".
      permissions: ['metadata.definitions.read', 'metadata.records.read', 'parties.read', 'catalog.read', 'catalog.write', 'inventory.read', 'inventory.write', 'inventory.cost.read'],
    },
  }),
}))
vi.mock('./auth/TenantSwitcher', () => ({ TenantSwitcher: () => null }))
vi.mock('./pages/EntityPage', () => ({ EntityPage: ({ entity }: { entity: string }) => <p>page:entity:{entity}</p> }))
vi.mock('./journal/StockDocumentsJournal', () => ({
  StockDocumentsJournal: ({ kind }: { kind: string }) => <p>page:journal:stock:{kind}</p>,
}))

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('where a warehouse worker lands (GH #1005)', () => {
  it.each([
    ['az', 'Bölmələr', 'Anbar', 'Bölmə menyusu', 'Mədaxil'],
    ['en', 'Sections', 'Warehouse', 'Section menu', 'Goods receipt'],
  ] as const)('opens the goods receipts, in %s', async (locale, sectionsName, section, submenuName, item) => {
    vi.stubGlobal('matchMedia', () => ({ matches: false, addEventListener: () => {}, removeEventListener: () => {} }))
    const storage = new Map<string, string>()
    render(
      <LocaleProvider
        initialLocale={locale}
        initialMessages={locale === 'az' ? { ...en, ...az } : en}
        storage={{ getItem: (key) => storage.get(key) ?? null, setItem: (key, value) => void storage.set(key, value) } as Storage}
      >
        <App />
      </LocaleProvider>,
    )

    expect(await screen.findByText('page:journal:stock:receipt')).toBeTruthy()
    expect(screen.queryByText('page:entity:customer')).toBeNull()
    const current = (name: string) => within(screen.getByRole('navigation', { name })).getAllByRole('button').filter((button) => button.getAttribute('aria-current'))
    expect(current(sectionsName).map((button) => button.textContent)).toEqual([section])
    expect(current(submenuName).map((button) => button.textContent)).toEqual([item])
  })
})
