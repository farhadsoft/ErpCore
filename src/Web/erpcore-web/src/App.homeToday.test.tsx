import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import App from './App'
import { LocaleProvider } from './i18n/LocaleProvider'
import az from './locales/az.json'
import en from './locales/en.json'

/* ERPCO-809: a shop's name in "Today" on Home opens the payments journal on that shop. The journal is a stub. */

vi.mock('./auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({
    user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['reporting.sales', 'payments.read'] },
  }),
}))
vi.mock('./auth/TenantSwitcher', () => ({ TenantSwitcher: () => null }))
vi.mock('./journal/RegisterJournals', async (original) => ({
  ...(await original<object>()),
  PaymentsJournal: ({ initialShop }: { initialShop?: string }) => <p>page:payments:{initialShop ?? 'none'}</p>,
}))

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

it("opens a shop's day total from Home", async () => {
  vi.stubGlobal('matchMedia', () => ({ matches: false, addEventListener: () => {}, removeEventListener: () => {} }))
  vi.stubGlobal('fetch', async (input: RequestInfo | URL) =>
    String(input) === '/api/reporting/dashboard/day'
      ? new Response(
          JSON.stringify({
            today: '2026-12-28',
            currency: 'AZN',
            day: { sales: '1', money: '1', shops: [{ warehouseId: 'w1', name: 'Gənclik', sales: '1', money: '1' }] },
          }),
        )
      : new Response('{}', { status: 404 }),
  )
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

  fireEvent.click((await screen.findAllByRole('button', { name: az['nav.window.home'] }))[0])
  fireEvent.click(await screen.findByRole('button', { name: 'Gənclik' }))

  expect(await screen.findByText('page:payments:w1')).toBeTruthy()
})
