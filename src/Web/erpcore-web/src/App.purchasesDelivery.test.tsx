import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import App from './App'
import { useDocuments } from './components/documentWindows'
import { LocaleProvider } from './i18n/LocaleProvider'
import az from './locales/az.json'
import en from './locales/en.json'

/* ERPCO-1039 (decision 222): the delivery is reached from Alış as well, and a delivery opened there stays there. */

vi.mock('./auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({
    user: {
      userId: 'u-1',
      email: 'anbar@demo.example.com',
      tenantId: 't-a',
      permissions: ['metadata.definitions.read', 'metadata.records.read', 'parties.read', 'catalog.read', 'inventory.read', 'inventory.write'],
    },
  }),
}))
vi.mock('./auth/TenantSwitcher', () => ({ TenantSwitcher: () => null }))
vi.mock('./pages/EntityPage', () => ({ EntityPage: ({ entity }: { entity: string }) => <p>page:entity:{entity}</p> }))
vi.mock('./journal/StockDocumentsJournal', () => ({
  StockDocumentsJournal: function Journal({ kind }: { kind: string }) {
    const documents = useDocuments()
    return (
      <>
        <p>page:journal:stock:{kind}</p>
        <button type="button" onClick={() => documents.open({ type: 'receipt', id: null })}>
          new delivery
        </button>
      </>
    )
  },
}))
vi.mock('./documents/DocumentScreen', () => ({ DocumentScreen: () => <p>page:document</p> }))

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const current = (name: string) =>
  within(screen.getByRole('navigation', { name }))
    .getAllByRole('button')
    .filter((button) => button.getAttribute('aria-current'))
    .map((button) => button.textContent)

describe('the delivery under purchases', () => {
  it('is in the menu of "Alış", and a new delivery made there belongs there', async () => {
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
    // A warehouse worker still lands in the warehouse.
    await screen.findByText('page:journal:stock:receipt')
    expect(current('Bölmələr')).toEqual(['Anbar'])

    fireEvent.click(within(screen.getByRole('navigation', { name: 'Bölmələr' })).getByRole('button', { name: 'Alış' }))
    // The section still opens its own screen; the delivery is a line of its menu.
    expect(screen.getByText('page:entity:supplier')).toBeTruthy()
    fireEvent.click(within(screen.getByRole('navigation', { name: 'Bölmə menyusu' })).getByRole('button', { name: 'Mədaxil' }))
    expect(await screen.findByText('page:journal:stock:receipt')).toBeTruthy()
    expect(current('Bölmələr')).toEqual(['Alış'])
    expect(current('Bölmə menyusu')).toEqual(['Mədaxil'])

    fireEvent.click(screen.getByRole('button', { name: 'new delivery' }))
    expect(await screen.findByText('page:document')).toBeTruthy()
    expect(current('Bölmələr')).toEqual(['Alış'])
    expect(current('Bölmə menyusu')).toEqual(['Mədaxil'])
  })
})
