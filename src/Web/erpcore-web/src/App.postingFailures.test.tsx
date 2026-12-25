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

/* ERPCO-651: the page of refused postings also lists the documents nobody refused and that still have no journal entry. */

vi.mock('./auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({
    user: { userId: 'u-1', email: 'accountant@demo.example.com', tenantId: 't-a', permissions: ['ledger.read'] },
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

describe('Posting failures (ERPCO-651)', () => {
  beforeEach(() => {
    resetUnsavedChanges()
    vi.stubGlobal(
      'matchMedia',
      () => ({ matches: false, addEventListener: vi.fn(), removeEventListener: vi.fn(), addListener: vi.fn(), removeListener: vi.fn() }),
    )
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) =>
        new Response(String(input) === '/api/ledger/unposted' ? '{"total":0,"documents":[]}' : '[]', {
          status: 200,
          headers: { 'Content-Type': 'application/json' },
        }),
      ),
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

  it('shows both lists on one page', async () => {
    // The section bar is first; the phone menu repeats it.
    fireEvent.click((await screen.findAllByRole('button', { name: az['nav.section.reports'] }))[0])
    fireEvent.click(screen.getByRole('button', { name: az['nav.item.postingFailures'] }))

    expect(await screen.findByText(az['postingFailures.noneOpen'])).toBeTruthy()
    expect(await screen.findByText(az['unposted.none'])).toBeTruthy()
  })
})
