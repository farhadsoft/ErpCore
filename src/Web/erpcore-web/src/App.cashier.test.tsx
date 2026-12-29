import { cleanup, render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import App from './App'
import { LocaleProvider } from './i18n/LocaleProvider'
import az from './locales/az.json'
import en from './locales/en.json'

/* GH #1640: the cashier signed in on the list of sales documents. Theirs is Home, with the three things of a day at the counter. */

vi.mock('./auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({
    user: {
      userId: 'u-1',
      email: 'kassir@demo.example.com',
      tenantId: 't-a',
      // The starter role "Cashier".
      permissions: ['metadata.definitions.read', 'parties.read', 'parties.add_customer', 'catalog.read', 'inventory.read', 'sales.read', 'sales.write', 'sales.post', 'payments.read', 'payments.write', 'payments.refund'],
    },
  }),
}))
vi.mock('./auth/TenantSwitcher', () => ({ TenantSwitcher: () => null }))

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('where a cashier lands (GH #1640)', () => {
  it.each([
    ['az', 'Bölmələr', 'Əsas', /^Sat\s?Yeni satış$/],
    ['en', 'Sections', 'Home', /^Sell\s?A new sale$/],
  ] as const)('opens Home with the focus on Sell, in %s', async (locale, sectionsName, home, sell) => {
    vi.stubGlobal('matchMedia', () => ({ matches: false, addEventListener: () => {}, removeEventListener: () => {} }))
    vi.stubGlobal('fetch', vi.fn(async () => new Response('[]', { status: 200, headers: { 'Content-Type': 'application/json' } })))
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

    const button = await screen.findByRole('button', { name: sell })
    expect(document.activeElement).toBe(button)
    const current = within(screen.getByRole('navigation', { name: sectionsName }))
      .getAllByRole('button')
      .filter((candidate) => candidate.getAttribute('aria-current'))
    expect(current.map((candidate) => candidate.textContent)).toEqual([home])
  })
})
