import { cleanup, fireEvent, render, screen, within, waitFor } from '@testing-library/react'
import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { afterEach, beforeEach, describe, expect, it, onTestFinished, vi } from 'vitest'
import App from './App'
import { LocaleProvider } from './i18n/LocaleProvider'
import az from './locales/az.json'
import en from './locales/en.json'
import { resetUnsavedChanges } from './unsaved'
import { sellingCompany } from './testingSold'

// This file renders the whole shell, which takes 0.3 to 1.7 s a test alone and several times that on a machine busy with other work;
// the default 5 s limit then cut off tests that were only slow, not stuck. Only the files that do this say so.
vi.setConfig({ testTimeout: 15_000 })

/*
 * GH #817: one window per screen adds up, so the strip keeps the tab on screen in view and can close windows in one go. The
 * pages are stubs; the catalog stub holds a field, so that a window can be given unsaved work.
 */

vi.mock('./auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({ user: { userId: 'u-1', email: 'admin@demo.example.com', tenantId: 't-a', permissions: ['*'] } }),
}))
vi.mock('./auth/TenantSwitcher', () => ({ TenantSwitcher: () => null }))
vi.mock('./pages/EntityPage', async () => {
  const { useState } = await import('react')
  const { useUnsavedChanges } = await import('./unsaved')
  return {
    EntityPage: function Catalog({ entity }: { entity: string }) {
      const [value, setValue] = useState('')
      useUnsavedChanges(value !== '')
      const label = `field:${entity}`
      return <input aria-label={label} value={value} onChange={(event) => setValue(event.target.value)} />
    },
  }
})
const homeText = vi.hoisted(() => 'page:home')
vi.mock('./pages/DashboardPage', () => ({ DashboardPage: () => null }))
vi.mock('./pages/HomePage', () => ({ HomePage: () => <p>{homeText}</p> }))
vi.mock('./documents/SalesDocuments', () => ({ SalesDocuments: () => null }))
vi.mock('./documents/SalesOrders', () => ({ SalesOrders: () => null }))
vi.mock('./journal/RegisterJournals', () => ({ PaymentsJournal: () => null, MovementsJournal: () => null }))
vi.mock('./journal/CatalogJournals', () => ({ UnitsJournal: () => null, VatRatesJournal: () => null, PriceListsJournal: () => null }))
vi.mock('./inventory/StockPostingForm', () => ({ StockPostingForm: () => null }))
vi.mock('./inventory/StockCounts', () => ({ StockCounts: () => null }))
vi.mock('./inventory/Warehouses', () => ({ Warehouses: () => null }))
vi.mock('./ledger/TrialBalance', () => ({ TrialBalance: () => null }))
vi.mock('./ledger/AccountCard', () => ({ AccountCard: () => null }))
vi.mock('./ledger/ChartOfAccounts', () => ({ ChartOfAccounts: () => null }))
vi.mock('./ledger/PostingFailures', () => ({ PostingFailures: () => null }))
vi.mock('./audit/AuditLog', () => ({ AuditLog: () => null }))
vi.mock('./members/Members', () => ({ Members: () => null }))
vi.mock('./settings/SettingsPage', () => ({ SettingsPage: () => null }))
vi.mock('./pages/ReportsPage', () => ({ ReportsPage: () => null }))
vi.mock('./pages/StudioPage', () => ({ StudioPage: () => null }))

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

/** What each call to scrollIntoView was made on; jsdom has neither layout nor the method. */
const scrolled: Element[] = []
/** The width of the tabs and of the room for them; jsdom lays nothing out, so a test says. */
let widths = { scroll: 0, client: 0 }

beforeEach(() => {
  resetUnsavedChanges()
  scrolled.length = 0
  widths = { scroll: 0, client: 0 }
  Element.prototype.scrollIntoView = function (this: Element) {
    scrolled.push(this)
  }
  sellingCompany()
  vi.spyOn(Element.prototype, 'scrollWidth', 'get').mockImplementation(() => widths.scroll)
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockImplementation(() => widths.client)
  vi.stubGlobal(
    'matchMedia',
    () => ({ matches: false, addEventListener: vi.fn(), removeEventListener: vi.fn(), addListener: vi.fn(), removeListener: vi.fn() }),
  )
  render(
    <LocaleProvider initialLocale="az" initialMessages={{ ...en, ...az }} storage={memoryStorage()}>
      <App />
    </LocaleProvider>,
  )
})

afterEach(() => {
  cleanup()
  Reflect.deleteProperty(Element.prototype, 'scrollIntoView')
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
})

const text = (key: keyof typeof az, values: Record<string, string | number> = {}) =>
  Object.entries(values).reduce((result, [name, value]) => result.replace(`{${name}}`, String(value)), az[key])

const click = (name: string) => fireEvent.click(screen.getByRole('button', { name }))
// By class, not by role: the strip is read while a list or a question is over it, and the phone list carries the same name.
const stripElement = () => document.querySelector<HTMLElement>('nav.window-strip')!
const strip = () => within(stripElement())
const tabs = () => [...stripElement().querySelectorAll('.window-scroll .window-open')].map((tab) => tab.textContent)
const current = () => stripElement().querySelector('[aria-current="page"]')!
const pick = (name: string) => fireEvent.click(strip().getByRole('button', { name: text('nav.window.open', { name }) }))
const type = (entity: string, value: string) => fireEvent.change(screen.getByRole('textbox', { name: `field:${entity}` }), { target: { value } })
const question = () => within(screen.getByRole('alertdialog'))
const answer = (name: string) => fireEvent.click(question().getByRole('button', { name: new RegExp(`^${name}`) }))

const openList = () => click(text('nav.window.listName', { count: tabs().length }))
const listElement = () => screen.getByRole('dialog', { name: new RegExp(az['nav.window.listTitle'].split(' (')[0]) })
const list = () => within(listElement())
const rows = () => [...listElement().querySelectorAll('.window-row-open')]
const rowNames = () => rows().map((row) => row.querySelector('.window-row-text > span')!.textContent)
const fromList = (key: keyof typeof az) => {
  openList()
  fireEvent.click(list().getByRole('button', { name: az[key] }))
}

/** Every screen of every section, one after another, as in the walk. */
function openEverything() {
  const sections = [...screen.getByRole('navigation', { name: az['nav.sections'] }).querySelectorAll('button')]
  for (const section of sections) {
    fireEvent.click(section)
    const menu = screen.queryByRole('navigation', { name: az['nav.submenu'] })
    for (const item of menu?.querySelectorAll('button.nav-item:not([aria-disabled="true"])') ?? []) fireEvent.click(item)
  }
}

/** Sales documents (the landing), then customers, suppliers, the warehouse's first screen and products; the last is on screen. */
function openFive() {
  click('Müştərilər')
  click('Alış')
  click('Anbar')
  click('Məhsullar')
}

/** Customers and suppliers hold unsaved work, the other three hold none; products is on screen. */
function openSomeWithUnsaved() {
  openFive()
  pick('Müştərilər')
  type('customer', 'x')
  pick('Təchizatçılar')
  type('supplier', 'y')
  pick('Məhsullar')
}

describe('window strip (GH #817)', () => {
  it('keeps the tab of the screen on show in view, however many are open', () => {
    openEverything()
    expect(tabs().length).toBeGreaterThanOrEqual(15)
    expect(scrolled.at(-1)!.contains(current())).toBe(true)

    pick('Müştərilər')
    expect(current().textContent).toBe('Müştərilər')
    expect(scrolled.at(-1)!.contains(current())).toBe(true)
  })

  it('comes back to the place a list was left at, though bringing its tab into view moves the page (decision 175)', () => {
    let y = 0
    const own = Object.getOwnPropertyDescriptor(window, 'scrollY')
    onTestFinished(() => void (own ? Object.defineProperty(window, 'scrollY', own) : Reflect.deleteProperty(window, 'scrollY')))
    Object.defineProperty(window, 'scrollY', { configurable: true, get: () => y })
    vi.spyOn(window, 'scrollTo').mockImplementation(((_x: number, top: number) => {
      y = top
    }) as typeof window.scrollTo)
    // A browser scrolls the page up to the strip to show the tab.
    Element.prototype.scrollIntoView = () => {
      y = 0
    }
    openFive()
    y = 500
    pick('Müştərilər')
    expect(y).toBe(0)

    pick('Məhsullar')
    expect(y).toBe(500)
  })

  it('shows the scroll arrows, out of the keyboard and screen reader order, only when the tabs do not fit', () => {
    const arrows = () => [...stripElement().querySelectorAll<HTMLButtonElement>('.window-scroll-button')]
    openFive()
    expect(arrows()).toEqual([])

    widths = { scroll: 900, client: 500 }
    pick('Müştərilər')

    expect(arrows().map((arrow) => [arrow.tabIndex, arrow.getAttribute('aria-hidden')])).toEqual([
      [-1, 'true'],
      [-1, 'true'],
    ])
    expect(scrolled.at(-1)!.contains(current())).toBe(true)
  })

  it('takes a tab of which only the close button would show out of sight, until it is scrolled back', () => {
    openFive()
    const scroller = stripElement().querySelector<HTMLElement>('.window-scroll')!
    /** Where each tab's name ends, counted from the start of the scrolling room, which is at 100. */
    const scrollTo = (ends: number[]) => {
      const names = [...scroller.querySelectorAll('.window-open')]
      vi.spyOn(Element.prototype, 'getBoundingClientRect').mockImplementation(function (this: Element) {
        const at = names.indexOf(this)
        return (at < 0 ? { left: 100, right: 600, width: 500 } : { right: 100 + ends[at], width: 90 }) as DOMRect
      })
      fireEvent.scroll(scroller)
    }
    const cut = () => [...scroller.children].map((tab) => tab.hasAttribute('data-cut'))

    scrollTo([-60, 31, 32, 200, 300])
    expect(cut()).toEqual([true, true, false, false, false])

    scrollTo([90, 180, 270, 360, 450])
    expect(cut()).toEqual([false, false, false, false, false])
  })

  it('keeps a cut tab in the keyboard order: it is unseen, not removed', () => {
    const css = readFileSync(resolve(process.cwd(), 'src/styles/components.css'), 'utf8')
    const rule = /\.window-scroll \.window-tab\[data-cut\]:not\(:focus-within\) \{([^}]*)\}/.exec(css)?.[1] ?? ''

    expect(rule).toContain('opacity: 0;')
    expect(rule).toContain('pointer-events: none;')
    expect(rule).not.toMatch(/visibility|display/)
  })

  it('marks a tab and its row while the window holds unsaved work, in words for a screen reader', () => {
    openFive()
    type('product', 'x')

    const tab = strip().getByRole('button', { name: text('nav.window.openUnsaved', { name: 'Məhsullar' }) })
    expect(tab.querySelector('svg')).toBeTruthy()
    openList()
    expect(list().getByRole('button', { name: new RegExp(`Məhsullar ${az['nav.window.unsaved']}`) })).toBeTruthy()

    fireEvent.keyDown(document.activeElement!, { key: 'Escape' })
    type('product', '')

    expect(strip().getByRole('button', { name: text('nav.window.open', { name: 'Məhsullar' }) }).querySelector('svg')).toBeNull()
  })

  it('lists every open window, with the one on screen marked and focused', () => {
    openFive()
    pick('Müştərilər')

    openList()

    expect(rowNames()).toEqual(tabs())
    expect(rows().map((row) => row.getAttribute('aria-current'))).toEqual([null, 'true', null, null, null])
    expect(document.activeElement).toBe(rows()[1])

    fireEvent.keyDown(document.activeElement!, { key: 'ArrowDown' })
    expect(document.activeElement).toBe(rows()[2])
  })

  it('closes a clean window from the list, which stays open with the focus on the next row', () => {
    openFive()
    openList()

    fireEvent.click(list().getByRole('button', { name: text('nav.window.close', { name: 'Müştərilər' }) }))

    expect(rowNames()).toEqual(['Satış sənədləri', 'Təchizatçılar', 'Mədaxil', 'Məhsullar'])
    expect(document.activeElement).toBe(rows()[1])
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('shows a window with unsaved work and asks, when it is closed from the list', () => {
    openFive()
    pick('Müştərilər')
    type('customer', 'x')
    pick('Məhsullar')
    openList()

    fireEvent.click(list().getByRole('button', { name: text('nav.window.close', { name: 'Müştərilər' }) }))

    expect(current().textContent).toBe('Müştərilər')
    expect(screen.getByRole('alertdialog').textContent).toContain(az['form.leave.confirm'])
    answer(az['form.leave.no'])
    expect(tabs()).toContain('Müştərilər')
  })

  it('closes all others without a question when nothing is unsaved, keeping the one on screen', () => {
    openEverything()
    pick('Müştərilər')

    fromList('nav.window.closeOthers')

    expect(tabs()).toEqual(['Müştərilər'])
    expect(current().textContent).toBe('Müştərilər')
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('names the windows with unsaved work in one question and closes nothing before the answer', async () => {
    openSomeWithUnsaved()
    const before = tabs()

    fromList('nav.window.closeOthers')

    expect(screen.getByRole('alertdialog').textContent).toContain('2 pəncərədə saxlanmamış dəyişiklik var')
    expect([...screen.getByRole('alertdialog').querySelectorAll('dt')].map((name) => name.textContent)).toEqual(['Müştərilər', 'Təchizatçılar'])
    expect(tabs()).toEqual(before)
    await waitFor(() => expect(document.activeElement).toBe(question().getByRole('button', { name: new RegExp(`^${az['journal.confirm.cancel']}`) })))

    answer(az['journal.confirm.cancel'])

    expect(tabs()).toEqual(before)
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('closes only the clean windows on "close the rest"', () => {
    openSomeWithUnsaved()
    fromList('nav.window.closeOthers')

    answer(az['nav.window.bulk.rest'])

    expect(tabs()).toEqual(['Müştərilər', 'Təchizatçılar', 'Məhsullar'])
    expect(current().textContent).toBe('Məhsullar')
    expect(screen.getByRole<HTMLInputElement>('textbox', { name: 'field:product' })).toBeTruthy()
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('drops the unsaved work only on the answer that says so', () => {
    openSomeWithUnsaved()
    fromList('nav.window.closeOthers')

    answer(az['nav.window.bulk.drop'])

    expect(tabs()).toEqual(['Məhsullar'])
    expect(current().textContent).toBe('Məhsullar')
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('ends on Home after "close all"', () => {
    openFive()

    fromList('nav.window.closeAll')

    expect(tabs()).toEqual([])
    expect(screen.getByText('page:home')).toBeTruthy()
  })

  it('asks before "close all" drops anything, and offers no "close the rest" when every window has unsaved work', () => {
    click('Müştərilər')
    type('customer', 'x')
    openList()
    fireEvent.click(list().getByRole('button', { name: text('nav.window.close', { name: 'Satış sənədləri' }) }))
    fireEvent.click(list().getByRole('button', { name: az['nav.window.closeAll'] }))

    expect(question().queryByRole('button', { name: az['nav.window.bulk.rest'] })).toBeNull()
    expect(tabs()).toEqual(['Müştərilər'])

    answer(az['nav.window.bulk.drop'])

    expect(tabs()).toEqual([])
    expect(screen.getByText('page:home')).toBeTruthy()
  })

  // With no window left there is no list button to give the focus back to, so it goes to Home's tab, not to the top of the page.
  const home = () => strip().getByRole('button', { name: az['nav.window.home'] })
  // As a keyboard user does it: the control has the focus when it is pressed.
  const press = (button: HTMLElement) => {
    button.focus()
    fireEvent.click(button)
  }
  const listButton = () => screen.getByRole('button', { name: text('nav.window.listName', { count: tabs().length }) })

  it('moves the focus to Home after "close all"', async () => {
    openFive()
    press(listButton())

    press(list().getByRole('button', { name: az['nav.window.closeAll'] }))

    expect(tabs()).toEqual([])
    await waitFor(() => expect(document.activeElement).toBe(home()))
  })

  it('moves the focus to Home after "close all" is answered through the unsaved question', async () => {
    openSomeWithUnsaved()
    press(listButton())
    press(list().getByRole('button', { name: az['nav.window.closeAll'] }))

    press(question().getByRole('button', { name: az['nav.window.bulk.drop'] }))

    expect(tabs()).toEqual([])
    await waitFor(() => expect(document.activeElement).toBe(home()))
  })

  it('moves the focus to Home after the last window is closed from the list', async () => {
    press(listButton())

    press(list().getByRole('button', { name: text('nav.window.close', { name: 'Satış sənədləri' }) }))

    expect(tabs()).toEqual([])
    await waitFor(() => expect(document.activeElement).toBe(home()))
  })

  it('moves the focus to Home after the last window, with unsaved work, is closed from the list', async () => {
    click('Müştərilər')
    type('customer', 'x')
    press(listButton())
    press(list().getByRole('button', { name: text('nav.window.close', { name: 'Satış sənədləri' }) }))
    press(list().getByRole('button', { name: text('nav.window.close', { name: 'Müştərilər' }) }))

    press(question().getByRole('button', { name: az['form.leave.yes'] }))

    expect(tabs()).toEqual([])
    await waitFor(() => expect(document.activeElement).toBe(home()))
  })

  it('says why "close all others" is off with one window, and leaves it out on Home', () => {
    openList()
    const others = list().getByRole('button', { name: az['nav.window.closeOthers'] })
    expect(others.getAttribute('aria-disabled')).toBe('true')
    expect(list().getByText(az['nav.window.noOthers'])).toBeTruthy()
    fireEvent.click(others)
    expect(tabs()).toEqual(['Satış sənədləri'])

    fireEvent.keyDown(document.activeElement!, { key: 'Escape' })
    click(az['nav.home'])
    openList()

    expect(list().queryByRole('button', { name: az['nav.window.closeOthers'] })).toBeNull()
    expect(list().getByRole('button', { name: az['nav.window.closeAll'] })).toBeTruthy()
  })
})

describe('open windows in the phone menu (GH #817)', () => {
  const openMenu = () => click(az['nav.menu'])
  const menu = () => screen.getByRole('dialog', { name: az['nav.menu'] })
  const row = () => within(menu()).getByRole('button', { name: text('nav.window.listTitle', { count: tabs().length }) })

  it('is the first thing in the menu, closed until asked for, and does not scroll the menu', () => {
    openFive()
    const calls = scrolled.length
    openMenu()

    expect(row().getAttribute('aria-expanded')).toBe('false')
    expect(menu().querySelectorAll('.window-row')).toHaveLength(0)
    const sections = within(menu()).getByRole('navigation', { name: az['nav.sections'] })
    expect(row().compareDocumentPosition(sections) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()

    fireEvent.click(row())

    expect(menu().querySelectorAll('.window-row')).toHaveLength(5)
    expect(scrolled.length).toBe(calls)
  })

  it('stays open when a clean window is closed, and closes to ask about one with unsaved work', () => {
    openFive()
    pick('Müştərilər')
    type('customer', 'x')
    pick('Məhsullar')
    openMenu()
    fireEvent.click(row())

    fireEvent.click(within(menu()).getByRole('button', { name: text('nav.window.close', { name: 'Təchizatçılar' }) }))

    expect(menu().querySelectorAll('.window-row')).toHaveLength(4)

    fireEvent.click(within(menu()).getByRole('button', { name: text('nav.window.close', { name: 'Müştərilər' }) }))

    expect(screen.queryByRole('dialog', { name: az['nav.menu'] })).toBeNull()
    expect(screen.getByRole('alertdialog').textContent).toContain(az['form.leave.confirm'])
  })

  it('leaves the focus on the menu button after "close all" from the menu', async () => {
    openFive()
    const button = screen.getByRole('button', { name: az['nav.menu'] })
    button.focus()
    openMenu()
    fireEvent.click(row())

    fireEvent.click(within(menu()).getByRole('button', { name: az['nav.window.closeAll'] }))

    expect(tabs()).toEqual([])
    // Two frames: the menu gives the focus back in one, and the strip looks in the next.
    await new Promise((resolve) => requestAnimationFrame(() => requestAnimationFrame(resolve)))
    expect(document.activeElement).toBe(button)
  })

  it('closes all others from the menu', () => {
    openFive()
    openMenu()
    fireEvent.click(row())

    fireEvent.click(within(menu()).getByRole('button', { name: az['nav.window.closeOthers'] }))

    expect(screen.queryByRole('dialog', { name: az['nav.menu'] })).toBeNull()
    expect(tabs()).toEqual(['Məhsullar'])
  })
})
