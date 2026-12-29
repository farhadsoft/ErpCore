// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import App from './App'
import { LocaleProvider } from './i18n/LocaleProvider'
import az from './locales/az.json'
import en from './locales/en.json'

/* ERPCO-809: the menu line "Günün yekunu" opens the payments journal on its day total. The journal is a stub. */

vi.mock('./auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({
    user: { userId: 'u-1', email: 'kassa@demo.example.com', tenantId: 't-a', permissions: ['payments.read'] },
  }),
}))
vi.mock('./auth/TenantSwitcher', () => ({ TenantSwitcher: () => null }))
vi.mock('./journal/RegisterJournals', async (original) => ({
  ...(await original<object>()),
  PaymentsJournal: ({ dayTotal }: { dayTotal?: boolean }) => <p>page:payments:{dayTotal ? 'day' : 'entries'}</p>,
}))

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('the day total in the menu (ERPCO-809)', () => {
  it('opens a window of its own on the day total', async () => {
    vi.stubGlobal('matchMedia', () => ({ matches: false, addEventListener: () => {}, removeEventListener: () => {} }))
    const storage = new Map<string, string>()
    render(
      <LocaleProvider
        initialLocale="az"
        initialMessages={{ ...en, ...az }}
        storage={{ getItem: (key) => storage.get(key) ?? null, setItem: (key, value) => void storage.set(key, value) } as Storage}
      >
        <App />
      </LocaleProvider>,
    )
    expect(await screen.findByText('page:payments:entries')).toBeTruthy()

    const menu = screen.getByRole('navigation', { name: 'Bölmə menyusu' })
    fireEvent.click(within(menu).getByRole('button', { name: 'Günün yekunu' }))

    expect(await screen.findByText('page:payments:day')).toBeTruthy()
    expect(within(menu).getByRole('button', { name: 'Günün yekunu' }).getAttribute('aria-current')).toBeTruthy()
  })
})
