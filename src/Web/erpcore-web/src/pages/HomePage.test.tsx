import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { recordOpen, saveUsage } from '../home/mostUsed'
import { LocaleProvider } from '../i18n/LocaleProvider'
import az from '../locales/az.json'
import en from '../locales/en.json'
import { ALL_ITEMS, SECTIONS } from '../navigation'
import { HomePage } from './HomePage'

// Home shows what the member's permissions allow (AC2-15); most tests are a holder of every permission.
const session = vi.hoisted(() => ({ permissions: ['*'] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: session.permissions } }),
}))

const messages = { ...en, ...az }
const say = (key: string) => messages[key as keyof typeof messages]

function renderHome(onOpen = vi.fn()) {
  render(
    <LocaleProvider initialLocale="az" initialMessages={messages}>
      <HomePage userId="u-1" tenantId="t-a" onOpen={onOpen} />
    </LocaleProvider>,
  )
  return onOpen
}

const used = () => within(screen.getByRole('complementary', { name: az['home.used.title'] }))
const usedNames = () =>
  used()
    .queryAllByRole('listitem')
    .map((row) => row.querySelector('.home-used-open span')?.textContent)

describe('Home (UI redesign v1)', () => {
  afterEach(() => {
    cleanup()
    localStorage.clear()
    session.permissions = ['*']
  })

  it('lists every section with every function that has a screen, and no section without one (GH #883)', () => {
    renderHome()

    const ready = SECTIONS.map((section) => ({
      label: section.label,
      items: section.groups.flatMap((group) => group.items.filter((item) => item.dest !== undefined)),
    })).filter((section) => section.items.length > 0)

    for (const section of ready) {
      const card = screen.getByRole('article', { name: say(section.label) })
      const listed = within(card)
        .getAllByRole('listitem')
        .map((row) => row.querySelector('button')?.textContent)
      expect(listed).toEqual(section.items.map((item) => say(item.label)))
    }
    expect(screen.getAllByRole('article')).toHaveLength(ready.length)
  })

  it('opens a function in its section', () => {
    const onOpen = renderHome()
    const card = within(screen.getByRole('article', { name: say('nav.section.sales') }))

    fireEvent.click(card.getByRole('button', { name: say('nav.item.priceLists') }))

    expect(onOpen).toHaveBeenLastCalledWith('sales', ALL_ITEMS.find((item) => item.label === 'nav.item.priceLists')?.id)
  })

  it('shows no figures to a member who may not read today by shop', () => {
    session.permissions = ['sales.read', 'payments.read']
    renderHome()

    expect(screen.queryByRole('table')).toBeNull()
    expect(document.querySelector('.tile, .kpi')).toBeNull()
  })

  it('lists the most opened screens, the most opened first', () => {
    const [first, second] = ALL_ITEMS.filter((item) => item.dest !== undefined)
    recordOpen(first.id, 'u-1', 't-a')
    recordOpen(second.id, 'u-1', 't-a')
    recordOpen(second.id, 'u-1', 't-a')

    const onOpen = renderHome()

    expect(usedNames()).toEqual([say(second.label), say(first.label)])
    fireEvent.click(used().getByRole('button', { name: new RegExp(`^${say(first.label)}`) }))
    expect(onOpen).toHaveBeenCalledWith(expect.any(String), first.id)
  })

  it('shows a screen that sits in two sections once, with its opens added up', () => {
    const [there, here] = ALL_ITEMS.filter((item) => item.label === 'nav.item.salesAnalysis')
    const other = ALL_ITEMS.find((item) => item.label === 'nav.item.priceLists')!
    for (const id of [there.id, here.id, here.id, other.id, other.id]) recordOpen(id, 'u-1', 't-a')

    const onOpen = renderHome()

    // Three opens in all put it above the two of the other screen; it opens where it was opened from most.
    expect(usedNames()).toEqual([say(here.label), say(other.label)])
    fireEvent.click(used().getByRole('button', { name: new RegExp(`^${say(here.label)}`) }))
    expect(onOpen).toHaveBeenCalledWith(expect.any(String), here.id)

    fireEvent.click(used().getByRole('button', { name: az['home.used.edit'] }))
    const offered = within(used().getByRole('combobox', { name: az['home.used.add'] })).getAllByRole('option')
    expect(offered.map((option) => option.textContent)).not.toContain(say(here.label))
  })

  it('keeps another user’s list apart', () => {
    recordOpen(ALL_ITEMS[0].id, 'u-2', 't-a')

    renderHome()

    expect(used().getByText(az['home.used.empty'])).toBeTruthy()
  })

  it('suggests where to start while nothing has been opened, and opens the choice', () => {
    const onOpen = renderHome()

    expect(used().getByText(az['home.used.start'])).toBeTruthy()
    fireEvent.click(used().getByRole('button', { name: say('nav.item.customers') }))
    expect(onOpen).toHaveBeenLastCalledWith('sales', 'sales.customers')
    fireEvent.click(used().getByRole('button', { name: say('nav.item.dashboard') }))
    expect(onOpen).toHaveBeenLastCalledWith('reports', 'reports.dashboard')
  })

  it('suggests nothing once something was opened', () => {
    recordOpen(ALL_ITEMS.filter((item) => item.dest !== undefined)[0].id, 'u-1', 't-a')

    renderHome()

    expect(used().queryByText(az['home.used.start'])).toBeNull()
  })

  it('lets the list be edited by hand, and keeps the edit', () => {
    const [first, second] = ALL_ITEMS.filter((item) => item.dest !== undefined)
    recordOpen(first.id, 'u-1', 't-a')
    recordOpen(first.id, 'u-1', 't-a')
    recordOpen(second.id, 'u-1', 't-a')
    renderHome()

    fireEvent.click(used().getByRole('button', { name: az['home.used.edit'] }))
    fireEvent.click(used().getByRole('button', { name: az['home.used.up'].replace('{name}', say(second.label)) }))
    expect(usedNames()).toEqual([say(second.label), say(first.label)])

    fireEvent.click(used().getByRole('button', { name: az['home.used.remove'].replace('{name}', say(first.label)) }))
    expect(usedNames()).toEqual([say(second.label)])

    cleanup()
    renderHome()
    expect(usedNames()).toEqual([say(second.label)])

    // Back to counting: the order of opening again.
    fireEvent.click(used().getByRole('button', { name: az['home.used.edit'] }))
    fireEvent.click(used().getByRole('button', { name: az['home.used.reset'] }))
    expect(usedNames()).toEqual([say(first.label), say(second.label)])
  })

  it('adds a screen chosen from the list', () => {
    const item = ALL_ITEMS.find((candidate) => candidate.dest !== undefined)!
    renderHome()

    fireEvent.click(used().getByRole('button', { name: az['home.used.edit'] }))
    fireEvent.change(used().getByRole('combobox', { name: az['home.used.add'] }), { target: { value: item.id } })

    expect(usedNames()).toEqual([say(item.label)])
  })

  it('shows a member without sales.read no sales documents in the cards, the most-used list or the shortcut list (AC2-15)', () => {
    session.permissions = ['payments.read', 'catalog.read']
    recordOpen('sales.documents', 'u-1', 't-a')
    recordOpen('sales.documents', 'u-1', 't-a')
    recordOpen('sales.prices', 'u-1', 't-a')
    renderHome()

    const sales = within(screen.getByRole('article', { name: say('nav.section.sales') }))
    expect(sales.queryByRole('button', { name: say('nav.item.salesDocuments') })).toBeNull()
    expect(sales.getByRole('button', { name: say('nav.item.paymentReceipts') })).toBeTruthy()
    expect(screen.getAllByRole('article').map((card) => card.getAttribute('aria-labelledby'))).toEqual([
      'home-sales',
      'home-purchases',
      'home-warehouse',
    ])
    // Stored, but not shown: the entry of the hidden item is ignored, the other one is listed.
    expect(usedNames()).toEqual([say('nav.item.priceLists')])
    fireEvent.click(used().getByRole('button', { name: az['home.used.edit'] }))
    const offered = within(used().getByRole('combobox', { name: az['home.used.add'] })).getAllByRole('option')
    expect(offered.map((option) => option.textContent)).not.toContain(say('nav.item.salesDocuments'))
    expect(offered.map((option) => option.textContent)).toContain(say('nav.item.paymentReceipts'))
  })

  it('does not delete the entries of an item the member cannot see, and lists them again with the permission', () => {
    // The user's own list holds a sales item and a lookup; the member then loses sales.read and edits the list under the cut menu.
    saveUsage({ opens: { 'sales.documents': 3 }, pinned: ['sales.documents', 'sales.prices'] }, 'u-1', 't-a')
    session.permissions = ['catalog.read']
    renderHome()
    expect(usedNames()).toEqual([say('nav.item.priceLists')])

    fireEvent.click(used().getByRole('button', { name: az['home.used.edit'] }))
    fireEvent.click(used().getByRole('button', { name: az['home.used.remove'].replace('{name}', say('nav.item.priceLists')) }))
    expect(usedNames()).toEqual([])
    const stored = JSON.parse(localStorage.getItem('erpcore.most-used.t-a.u-1') ?? 'null')
    expect(stored).toEqual({ opens: { 'sales.documents': 3 }, pinned: ['sales.documents'] })
    cleanup()

    session.permissions = ['*']
    renderHome()
    expect(usedNames()).toEqual([say('nav.item.salesDocuments')])
  })

  it('shows no section card and no list to a member whose permissions open nothing', () => {
    session.permissions = []
    renderHome()

    expect(screen.queryAllByRole('article')).toEqual([])
  })
})
