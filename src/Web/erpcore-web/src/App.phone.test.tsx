import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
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
 * The phone's menu (UI redesign v1, step 10). Which button shows at which width is CSS, proved in the browser; here the
 * menu does what the header and the side navigation do on a wide screen.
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

const click = (name: string) => fireEvent.click(screen.getByRole('button', { name }))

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

const openMenu = () => {
  click(az['nav.menu'])
  return within(screen.getByRole('dialog', { name: az['nav.menu'] }))
}
const menuShown = () => screen.queryByRole('dialog', { name: az['nav.menu'] }) !== null
/** The list of open windows is closed until asked for (GH #817). */
const openWindows = (menu: ReturnType<typeof openMenu>) => {
  fireEvent.click(menu.getByRole('button', { name: new RegExp(`^${az['nav.window.listTitle'].split(' (')[0]}`) }))
  return within(menu.getByRole('navigation', { name: az['nav.windows'] }))
}

describe('phone menu', () => {
  it('opens at the current section, and a screen picked in another section closes it', () => {
    renderApp()
    const menu = openMenu()
    expect(menu.getByRole('button', { name: 'Satış' }).getAttribute('aria-expanded')).toBe('true')
    expect(menu.getByRole('button', { name: 'Müştərilər' })).toBeTruthy()

    fireEvent.click(menu.getByRole('button', { name: 'Alış' }))
    // Only the section is unfolded; nothing has been opened yet.
    expect(menuShown()).toBe(true)
    fireEvent.click(menu.getByRole('button', { name: 'Təchizatçılar' }))

    expect(menuShown()).toBe(false)
    expect(screen.getByText('page:entity:supplier')).toBeTruthy()
  })

  it('switches between the open windows and goes home', () => {
    renderApp()
    click('Alış')
    let menu = openMenu()
    // The list's row says what it is under its name.
    fireEvent.click(openWindows(menu).getByRole('button', { name: 'Satış sənədləri Siyahı' }))
    expect(menuShown()).toBe(false)
    expect(screen.getByRole('button', { name: 'Satış' }).getAttribute('aria-current')).toBe('page')

    menu = openMenu()
    fireEvent.click(within(menu.getByRole('navigation', { name: az['nav.sections'] })).getByRole('button', { name: 'Əsas' }))
    expect(menuShown()).toBe(false)
    expect(screen.getByText('page:home')).toBeTruthy()
  })

  it('asks before a window with unsaved work is closed from the menu', async () => {
    renderApp()
    fireEvent.click(await screen.findByRole('button', { name: 'Yarat' }))
    fireEvent.change(await screen.findByRole('textbox', { name: 'Miqdar 1' }), { target: { value: '9' } })

    const menu = openMenu()
    fireEvent.click(openWindows(menu).getByRole('button', { name: az['nav.window.close'].replace('{name}', 'Yeni qaimə') }))

    expect(menuShown()).toBe(false)
    expect(screen.getByRole('alertdialog')).toBeTruthy()
  })
})
