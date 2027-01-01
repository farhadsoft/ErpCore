import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { useContext } from 'react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from './App'
import { apiFetch } from './auth/apiFetch'
import { DocumentsContext } from './components/documentWindows'
import { readKept } from './home/firstDay'
import { LocaleProvider } from './i18n/LocaleProvider'
import az from './locales/az.json'
import en from './locales/en.json'

/*
 * ERPCO-935, decision 207: a company that has not sold lands on the start list, a screen opened from a line of it has the way
 * back, and a save there says which line it did. The screens are stubs.
 */

// This file renders the whole shell, which takes several seconds a test on a machine busy with other work.
vi.setConfig({ testTimeout: 15_000 })

const session = vi.hoisted(() => ({ permissions: ['*'] as string[] }))
vi.mock('./auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({ user: { userId: 'u-1', email: 'admin@demo.example.com', tenantId: 't-a', permissions: session.permissions } }),
}))
vi.mock('./auth/TenantSwitcher', () => ({ TenantSwitcher: () => null }))
vi.mock('./home/TodayCard', () => ({ TodayCard: () => null }))
vi.mock('./documents/SalesDocuments', () => ({ SalesDocuments: () => <p>page:sales</p> }))
vi.mock('./tills/Tills', () => ({ Tills: () => <p>page:tills</p> }))
vi.mock('./documents/DocumentScreen', () => ({ DocumentScreen: () => <p>page:document</p> }))
vi.mock('./inventory/Warehouses', () => ({
  Warehouses: ({ startNew }: { startNew?: boolean }) => (
    <>
      <p>{startNew ? 'page:new warehouse' : 'page:warehouses'}</p>
      <button type="button" onClick={() => void apiFetch('/api/inventory/warehouses', { method: 'POST' })}>
        save the shop
      </button>
    </>
  ),
}))
vi.mock('./pages/EntityPage', () => ({
  EntityPage: () => {
    const documents = useContext(DocumentsContext)!
    return (
      <button type="button" onClick={() => documents.open({ type: 'product', id: null })}>
        new product
      </button>
    )
  },
}))

let sold = false
let shop = false
let failing: string | undefined
let asked: string[] = []

function answer(path: string): unknown {
  if (path === '/api/sales/invoices') return sold ? [{}] : []
  if (path === '/api/identity/company/calendar') return { today: '2026-12-30' }
  if (path === '/api/identity/company') return { name: 'Şəfəq' }
  if (path === '/api/sales/vat-status') return { today: '2026-12-30', isVatPayer: false }
  if (path === '/api/inventory/warehouses') return shop ? [{ id: 'w-1', kind: 'shop', isActive: true }] : []
  if (path === '/api/metadata/records/product' || path === '/api/inventory/documents') return { items: [], nextCursor: null }
  return []
}

beforeEach(() => {
  sold = false
  shop = false
  failing = undefined
  asked = []
  vi.stubGlobal('matchMedia', () => ({ matches: false, addEventListener: () => {}, removeEventListener: () => {} }))
  vi.stubGlobal('scrollTo', () => {})
  vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit) => {
    const path = new URL(String(input instanceof Request ? input.url : input), 'http://localhost').pathname
    asked.push(path)
    if (path === '/api/inventory/warehouses' && init?.method === 'POST') shop = true
    const status = path === failing ? 500 : 200
    return new Response(JSON.stringify(answer(path)), { status, headers: { 'Content-Type': 'application/json' } })
  })
})

afterEach(() => {
  cleanup()
  localStorage.clear()
  session.permissions = ['*']
  vi.unstubAllGlobals()
})

function signIn() {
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
}

const list = () => screen.findByRole('region', { name: 'Satışa hazırlıq' })
const back = () => screen.queryByRole('button', { name: 'Satışa hazırlıq' })
const openLine = async (title: RegExp) => fireEvent.click(within(await list()).getByRole('button', { name: title }))

describe('the start list and the way back to it (ERPCO-935)', () => {
  it('lands a company that has not sold on the list', async () => {
    signIn()

    expect(await list()).toBeTruthy()
    expect(screen.queryByText('page:sales')).toBeNull()
  })

  it('lands a company that has sold as before, and does not ask it again', async () => {
    sold = true
    signIn()

    expect(await screen.findByText('page:sales')).toBeTruthy()
    expect(readKept('u-1', 't-a').sold).toBe(true)

    cleanup()
    asked = []
    signIn()

    expect(screen.getByText('page:sales')).toBeTruthy()
    expect(asked).not.toContain('/api/sales/invoices')
  })

  it.each(['/api/sales/invoices', '/api/inventory/warehouses'])('lands as before when %s cannot be read', async (path) => {
    failing = path
    signIn()

    expect(await screen.findByText('page:sales')).toBeTruthy()
  })

  it('does not wait for anything once the list is closed', () => {
    localStorage.setItem('erpcore.first-day.t-a.u-1', JSON.stringify({ closed: true }))
    signIn()

    expect(screen.getByText('page:sales')).toBeTruthy()
  })

  it('opens the new warehouse form from the shop step (GH #1751)', async () => {
    signIn()
    await openLine(/Mağaza əlavə edin/)

    expect(await screen.findByText('page:new warehouse')).toBeTruthy()
  })

  it('has the way back over a screen opened from a line, and says which line a save has done', async () => {
    signIn()
    await openLine(/Mağaza əlavə edin/)

    expect(await screen.findByText('Hazır: 0 / 7')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'save the shop' }))

    expect(await screen.findByText('Yadda saxlanıldı. «Mağaza əlavə edin» hazırdır.')).toBeTruthy()
    expect(screen.getByText('Hazır: 1 / 7')).toBeTruthy()

    fireEvent.click(back()!)

    expect(await list()).toBeTruthy()
    expect(screen.queryByText(/Yadda saxlanıldı/)).toBeNull()
  })

  it('has it over a window opened from such a screen, and not over a screen opened from the menu', async () => {
    signIn()
    await openLine(/Məhsulları əlavə edin/)
    fireEvent.click(await screen.findByRole('button', { name: 'new product' }))

    expect(await screen.findByText('page:document')).toBeTruthy()
    await waitFor(() => expect(back()).toBeTruthy())

    const sections = screen.getByRole('navigation', { name: 'Bölmələr' })
    fireEvent.click(within(sections).getByRole('button', { name: 'Pul vəsaitləri' }))

    expect(await screen.findByText('page:tills')).toBeTruthy()
    await waitFor(() => expect(back()).toBeNull())
  })
})
