import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from './App'
import { LocaleProvider } from './i18n/LocaleProvider'
import az from './locales/az.json'
import en from './locales/en.json'
import { resetUnsavedChanges } from './unsaved'
import { isEmployeeList, OWN_EMPLOYEES } from './employees/testing'
import { sellingCompany } from './testingSold'

// This file renders the whole shell, which takes 0.3 to 1.7 s a test alone and several times that on a machine busy with other work;
// the default 5 s limit then cut off tests that were only slow, not stuck. Only the files that do this say so.
vi.setConfig({ testTimeout: 15_000 })

/*
 * The open-windows strip, the status bar and the shell's shortcuts (UI redesign v1). The sales journal and the invoice form are
 * the real ones, so closing a window over typed work is seen as a user would see it.
 */

vi.mock('./auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({ user: { userId: 'u-1', email: 'admin@demo.example.com', tenantId: 't-a', permissions: ['*'] } }),
}))
vi.mock('./auth/TenantSwitcher', () => ({ TenantSwitcher: () => null }))
vi.mock('./pages/HomePage', () => ({ HomePage: () => <p>page:home</p> }))
vi.mock('./pages/EntityPage', () => ({ EntityPage: ({ entity }: { entity: string }) => <p>page:entity:{entity}</p> }))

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

function renderApp() {
  render(
    <LocaleProvider initialLocale="az" initialMessages={{ ...en, ...az }} storage={memoryStorage()}>
      <App />
    </LocaleProvider>,
  )
}

const strip = () => within(screen.getByRole('navigation', { name: az['nav.windows'] }))
const tabs = () =>
  [...screen.getByRole('navigation', { name: az['nav.windows'] }).querySelectorAll('.window-open')].map((tab) => tab.textContent)
const currentTab = () => screen.getByRole('navigation', { name: az['nav.windows'] }).querySelector('[aria-current]')?.textContent
const click = (name: string) => fireEvent.click(screen.getByRole('button', { name }))
const pickTab = (name: string) =>
  fireEvent.click(strip().getByRole('button', { name: az['nav.window.open'].replace('{name}', name) }))
const closeTab = (name: string) =>
  fireEvent.click(strip().getByRole('button', { name: az['nav.window.close'].replace('{name}', name) }))
const hints = () => screen.getByRole('list', { name: az['status.shortcuts'] }).textContent
const press = (code: string, modifiers: KeyboardEventInit) => fireEvent.keyDown(window, { code, ...modifiers })

beforeEach(() => {
  resetUnsavedChanges()
  sellingCompany()
  vi.stubGlobal(
    'matchMedia',
    () => ({ matches: false, addEventListener: vi.fn(), removeEventListener: vi.fn(), addListener: vi.fn(), removeListener: vi.fn() }),
  )
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) =>
      new Response(JSON.stringify(isEmployeeList(input) ? OWN_EMPLOYEES : []), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      }),
    ),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('open windows', () => {
  it('keeps one tab per screen, in the order opened, and switches between them', () => {
    renderApp()
    expect(tabs()).toEqual(['Əsas', 'Satış sənədləri'])

    click('Alış')
    expect(tabs()).toEqual(['Əsas', 'Satış sənədləri', 'Təchizatçılar'])
    expect(currentTab()).toBe('Təchizatçılar')

    // The same screen reached from another section is the same window.
    click('Anbar')
    click('Məhsullar')
    click('Satış')
    click('Məhsullar')
    expect(tabs().filter((tab) => tab === 'Məhsullar')).toHaveLength(1)

    pickTab('Satış sənədləri')
    expect(currentTab()).toBe('Satış sənədləri')
    expect(screen.getByRole('button', { name: 'Satış' }).getAttribute('aria-current')).toBe('page')

    pickTab('Təchizatçılar')
    expect(screen.getByRole('button', { name: 'Alış' }).getAttribute('aria-current')).toBe('page')

    fireEvent.click(strip().getByRole('button', { name: 'Əsas' }))
    expect(screen.getByText('page:home')).toBeTruthy()
    expect(currentTab()).toBe('Əsas')
  })

  it('closes a window in the background without moving, and the one on screen to its left neighbour', () => {
    renderApp()
    click('Alış')
    click('Satış')
    click('Müştərilər')

    closeTab('Satış sənədləri')
    expect(currentTab()).toBe('Müştərilər')

    closeTab('Müştərilər')
    expect(tabs()).toEqual(['Əsas', 'Təchizatçılar'])
    expect(screen.getByText('page:entity:supplier')).toBeTruthy()

    closeTab('Təchizatçılar')
    expect(tabs()).toEqual(['Əsas'])
    expect(screen.getByText('page:home')).toBeTruthy()
  })

  it('asks before closing the window that holds unsaved work', async () => {
    renderApp()
    fireEvent.click(await screen.findByRole('button', { name: 'Yarat' }))
    const quantity = await screen.findByRole<HTMLInputElement>('textbox', { name: 'Miqdar 1' })
    fireEvent.change(quantity, { target: { value: '9' } })
    const answer = (name: string) => fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name }))

    // The new invoice has a window of its own beside the list (decision 175).
    closeTab('Yeni qaimə')
    answer('Qal')
    expect(tabs()).toEqual(['Əsas', 'Satış sənədləri', 'Yeni qaimə'])
    expect(quantity.value).toBe('9')

    closeTab('Yeni qaimə')
    answer('Çıx')
    expect(tabs()).toEqual(['Əsas', 'Satış sənədləri'])
    expect(currentTab()).toBe('Satış sənədləri')
  })
})

describe('status bar and shortcuts', () => {
  it('names the row keys only while list rows are on screen, and the signed-in user', async () => {
    const invoice = { id: 'i-1', kind: 'invoice', number: 'FV/1', status: 'posted', issueDate: '2026-12-01', currency: 'AZN', gross: '10.00' }
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        const list = String(input).startsWith('/api/sales/invoices?')
        const body = isEmployeeList(input) ? OWN_EMPLOYEES : list ? [invoice] : []
        return new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })
      }),
    )
    renderApp()
    await screen.findByRole('button', { name: 'FV/1' })
    await waitFor(() => expect(hints()).toContain(az['status.openRow']))
    expect(document.querySelector('.status-user')?.textContent).toBe('admin@demo.example.com')

    // The new document has a window of its own, and nothing on it opens with Enter.
    click('Yarat')
    await waitFor(() => expect(hints()).not.toContain(az['status.openRow']))
    expect(hints()).toContain(az['status.sections'])
  })

  it('does not name the row keys of a journal left in the background (GH #477)', async () => {
    const invoice = { id: 'i-1', kind: 'invoice', number: 'FV/1', status: 'posted', issueDate: '2026-12-01', currency: 'AZN', gross: '10.00' }
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        const list = String(input).startsWith('/api/sales/invoices?')
        return new Response(JSON.stringify(list ? [invoice] : []), { status: 200, headers: { 'Content-Type': 'application/json' } })
      }),
    )
    renderApp()
    await screen.findByRole('button', { name: 'FV/1' })
    await waitFor(() => expect(hints()).toContain(az['status.openRow']))

    click('Müştərilər')
    await waitFor(() => expect(hints()).not.toContain(az['status.openRow']))

    pickTab('Satış sənədləri')
    await waitFor(() => expect(hints()).toContain(az['status.openRow']))
  })

  it('opens a section on Alt+digit, but not on AltGr', () => {
    renderApp()

    press('Digit2', { altKey: true, ctrlKey: true })
    expect(currentTab()).toBe('Satış sənədləri')

    press('Digit2', { altKey: true })
    expect(screen.getByText('page:entity:supplier')).toBeTruthy()
  })

  it('puts the cursor in the search box on Ctrl+F, and leaves the second press to the browser', () => {
    renderApp()
    const box = screen.getByRole('combobox', { name: az['nav.searchLabel'] })

    expect(press('KeyF', { ctrlKey: true })).toBe(false)
    expect(document.activeElement).toBe(box)
    expect(fireEvent.keyDown(box, { code: 'KeyF', ctrlKey: true })).toBe(true)
  })

  it('stays quiet while a question is on screen', async () => {
    renderApp()
    fireEvent.click(await screen.findByRole('button', { name: 'Yarat' }))
    fireEvent.change(await screen.findByRole('textbox', { name: 'Miqdar 1' }), { target: { value: '9' } })
    closeTab('Yeni qaimə')
    expect(screen.getByRole('alertdialog')).toBeTruthy()

    expect(press('Digit3', { altKey: true })).toBe(true)
    expect(press('KeyF', { ctrlKey: true })).toBe(true)
  })
})
