import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from './App'
import { LocaleProvider } from './i18n/LocaleProvider'
import az from './locales/az.json'
import en from './locales/en.json'
import { resetUnsavedChanges } from './unsaved'
import { sellingCompany } from './testingSold'

// This file renders the whole shell; see App.shell.test.tsx for why the limit is raised.
vi.setConfig({ testTimeout: 15_000 })

/*
 * The shell shows what the member's permissions allow (AC2-15, GH #626): the side menu, the section bar, the phone menu, the
 * status bar and the window strip all read the one visible menu, and the member lands on the first item they may use. A hidden
 * item is not a control: nothing is deleted, and it is back when the permission is.
 */

const session = vi.hoisted(() => ({ permissions: ['*'] as string[] }))
vi.mock('./auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({ user: { userId: 'u-1', email: 'member@demo.example.com', tenantId: 't-a', permissions: session.permissions } }),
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

const tree = () => (
  <LocaleProvider initialLocale="az" initialMessages={{ ...en, ...az }} storage={memoryStorage()}>
    <App />
  </LocaleProvider>
)

const click = (name: string) => fireEvent.click(screen.getByRole('button', { name }))
const tabs = () =>
  [...screen.getByRole('navigation', { name: az['nav.windows'] }).querySelectorAll('.window-open')].map((tab) => tab.textContent)
const sectionButtons = () =>
  within(screen.getByRole('navigation', { name: az['nav.sections'] }))
    .getAllByRole('button')
    .map((button) => button.textContent)
const sideItems = () =>
  within(screen.getByRole('navigation', { name: az['nav.submenu'] }))
    .getAllByRole('button')
    .map((button) => button.textContent)
const hints = () => screen.getByRole('list', { name: az['status.shortcuts'] }).textContent

beforeEach(() => {
  resetUnsavedChanges()
  session.permissions = ['*']
  sellingCompany()
  vi.stubGlobal(
    'matchMedia',
    () => ({ matches: false, addEventListener: vi.fn(), removeEventListener: vi.fn(), addListener: vi.fn(), removeListener: vi.fn() }),
  )
  vi.stubGlobal(
    'fetch',
    vi.fn(async () => new Response('[]', { status: 200, headers: { 'Content-Type': 'application/json' } })),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('a member without sales.read', () => {
  beforeEach(() => {
    session.permissions = ['catalog.read', 'parties.read']
  })

  it('lands on the first item they may use, not on the sales documents', () => {
    render(tree())

    expect(tabs()).toEqual(['Əsas', 'Müştərilər'])
    expect(screen.getByText('page:entity:customer')).toBeTruthy()
    expect(screen.queryByText('page:home')).toBeNull()
  })

  it('sees no sales documents in the side menu', () => {
    render(tree())

    expect(sideItems()).not.toContain('Satış sənədləri')
    expect(sideItems()).toContain('Müştərilər')
  })

  it('sees only the sections that hold something for them, in the section bar', () => {
    render(tree())

    expect(sectionButtons()).toEqual(['Əsas', 'Satış', 'Alış', 'Anbar'])
  })

  it('counts only those sections in the status bar hint', () => {
    render(tree())

    expect(hints()).toContain('Alt+1…3')
  })

  it('sees no sales documents in the phone menu', () => {
    render(tree())
    click(az['nav.menu'])
    const menu = within(screen.getByRole('dialog', { name: az['nav.menu'] }))

    expect(menu.getByRole('button', { name: 'Satış' }).getAttribute('aria-expanded')).toBe('true')
    expect(menu.queryByRole('button', { name: 'Satış sənədləri' })).toBeNull()
    expect(menu.getByRole('button', { name: 'Müştərilər' })).toBeTruthy()
    // Only the sections that hold something for the member are listed.
    expect(
      within(menu.getByRole('navigation', { name: az['nav.sections'] }))
        .getAllByRole('button', { expanded: false })
        .map((button) => button.textContent),
    ).toEqual(['Alış', 'Anbar'])
  })

  it('has no tab for the sales documents, and gets it back with the permission', () => {
    const view = render(tree())
    click('Anbar')
    expect(tabs()).toEqual(['Əsas', 'Müştərilər', 'Məhsullar'])

    session.permissions = ['*']
    view.rerender(tree())
    expect(tabs()).toEqual(['Əsas', 'Müştərilər', 'Məhsullar'])
    click('Satış')
    click('Satış sənədləri')
    expect(tabs()).toEqual(['Əsas', 'Müştərilər', 'Məhsullar', 'Satış sənədləri'])

    // The permission goes: the window of the hidden item is ignored, not closed, and Home takes its place.
    session.permissions = ['catalog.read', 'parties.read']
    view.rerender(tree())
    expect(tabs()).toEqual(['Əsas', 'Müştərilər', 'Məhsullar'])
    expect(screen.getByText('page:home')).toBeTruthy()
    expect(screen.queryByRole('navigation', { name: az['nav.submenu'] })).toBeNull()

    session.permissions = ['*']
    view.rerender(tree())
    expect(tabs()).toContain('Satış sənədləri')
  })
})

describe('a member with no permission', () => {
  it('sees Home and nothing else', () => {
    session.permissions = []
    render(tree())

    expect(screen.getByText('page:home')).toBeTruthy()
    expect(sectionButtons()).toEqual(['Əsas'])
    expect(tabs()).toEqual(['Əsas'])
    expect(screen.queryByRole('navigation', { name: az['nav.submenu'] })).toBeNull()
  })
})

describe('a holder of every permission', () => {
  it('lands on the sales documents and sees the whole menu', () => {
    render(tree())

    expect(tabs()).toEqual(['Əsas', 'Satış sənədləri'])
    expect(screen.getByRole('button', { name: 'Satış sənədləri', current: 'page' })).toBeTruthy()
    expect(sectionButtons()).toEqual(['Əsas', 'Satış', 'Alış', 'Anbar', 'Pul vəsaitləri', 'Hesabatlar', 'Tənzimləmələr'])
    expect(hints()).toContain('Alt+1…6')
  })
})
