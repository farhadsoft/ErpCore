import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from './App'
import { resetSessionHold } from './auth/sessionHold'
import { LocaleProvider } from './i18n/LocaleProvider'
import az from './locales/az.json'
import en from './locales/en.json'
import { resetUnsavedChanges } from './unsaved'

// This file renders the whole shell; see App.unsaved.test.tsx for why its limit is longer.
vi.setConfig({ testTimeout: 15_000 })

/* GH #893: a member who reads stock but has no stock report opens the look-up screen from "Stock balances". */

vi.mock('./auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({
    user: { userId: 'u-1', email: 'seller@demo.example.com', tenantId: 't-a', permissions: ['inventory.read', 'catalog.read', 'sales.read'] },
  }),
}))
vi.mock('./auth/TenantSwitcher', () => ({ TenantSwitcher: () => null }))
vi.mock('./pages/HomePage', () => ({ HomePage: () => <p>page:home</p> }))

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

describe('Stock balances for a member without the stock report (GH #893)', () => {
  beforeEach(() => {
    resetUnsavedChanges()
    vi.stubGlobal(
      'matchMedia',
      () => ({ matches: false, addEventListener: vi.fn(), removeEventListener: vi.fn(), addListener: vi.fn(), removeListener: vi.fn() }),
    )
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => new Response('[]', { status: 200, headers: { 'Content-Type': 'application/json' } })),
    )
    render(
      <LocaleProvider initialLocale="az" initialMessages={{ ...en, ...az }} storage={memoryStorage()}>
        <App />
      </LocaleProvider>,
    )
  })
  afterEach(() => {
    cleanup()
    resetSessionHold()
    vi.unstubAllGlobals()
  })

  it.each(['nav.section.sales', 'nav.section.warehouse'] as const)('opens the look-up screen under %s', async (section) => {
    // The section bar is first; the phone menu repeats it.
    fireEvent.click((await screen.findAllByRole('button', { name: az[section] }))[0])
    fireEvent.click(screen.getByRole('button', { name: az['nav.item.stockBalances'] }))

    expect(await screen.findByRole('searchbox', { name: az['stockLookup.find'] })).toBeTruthy()
    expect(screen.getByText(az['stockLookup.prompt'])).toBeTruthy()
  })
})
