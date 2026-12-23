import { describe, expect, it } from 'vitest'
import type { SessionUser } from './auth/session'
import { ALL_ITEMS, firstLiveItem, menuOf, SECTIONS, visibleNavigation, visibleTo, type Destination } from './navigation'

/*
 * The redesign moves screens between sections; none may drop out of the menu. The list is what the menu reached before the
 * catalogs section was removed (UI redesign v1). The dashboard's figures moved from Home to Hesabatlar (step 5).
 */
const key = (dest: Destination) => [dest.view, dest.entity, dest.tab, dest.settingsTab].filter(Boolean).join(':')

const REACHABLE = [
  'accountCard',
  'accounts',
  'audit',
  'dashboard',
  'goodsIssue',
  'goodsReceipt',
  'goodsTransfer',
  'members',
  'movements',
  'orders',
  'payments',
  'postingFailures',
  'priceLists',
  'records:customer',
  'records:product',
  'records:supplier',
  'reports:receivables',
  'reports:sales',
  'reports:stock',
  'returns',
  'sales',
  'settings:company',
  'settings:formats',
  'stocktaking',
  'studio:customer',
  'trialBalance',
  'units',
  'vatRates',
  'warehouses',
]

describe('menu', () => {
  it('still reaches every screen it reached before the redesign', () => {
    const reached = new Set(ALL_ITEMS.flatMap((item) => (item.dest ? [key(item.dest)] : [])))

    expect([...reached].sort()).toEqual(REACHABLE)
  })

  it('gives every item its own id', () => {
    const ids = ALL_ITEMS.map((item) => item.id)

    expect(new Set(ids).size).toBe(ids.length)
  })
})

/*
 * The menu follows the member's permissions (AC2-15, GH #626): what the menu shows is the tree cut to what the member holds.
 */
const member = (...permissions: string[]): SessionUser => ({ userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions })
const idsOf = (sections: readonly (typeof SECTIONS)[number][]) =>
  sections.flatMap((section) => section.groups.flatMap((group) => group.items.map((item) => item.id)))

describe('the menu follows permissions', () => {
  it('names the permission of every live item, or says it is open', () => {
    const unnamed = ALL_ITEMS.filter((item) => item.dest !== undefined && item.requires === undefined && item.requiresAll === undefined && !item.open).map((item) => item.id)

    expect(unnamed).toEqual([])
  })

  it('shows a holder of every permission every item that has a screen, and no other (GH #883)', () => {
    const menu = visibleNavigation(member('*'))

    expect(idsOf(menu)).toEqual(ALL_ITEMS.filter((item) => item.dest !== undefined).map((item) => item.id))
    expect(menu.map((section) => section.id)).toEqual(['sales', 'purchases', 'warehouse', 'reports', 'settings'])
    expect(menu[1].groups.map((group) => group.id)).toEqual(['purchases.catalogs'])
  })

  it('cuts the menu to the member\'s permissions: an item with no sales.read is gone, one with a listed permission stays', () => {
    const cut = idsOf(visibleNavigation(member('catalog.read', 'reporting.sales')))

    expect(cut).not.toContain('sales.documents')
    expect(cut).toContain('sales.products')
    expect(cut).toContain('sales.analysis')
  })

  it('lets any one permission of a list be enough', () => {
    const listed = { id: 'i', label: 'nav.item.customers' as const, dest: { view: 'sales' as const }, requires: ['a.read', 'b.read'] }

    expect(visibleTo(member('b.read'), listed)).toBe(true)
    expect(visibleTo(member('c.read'), listed)).toBe(false)
    expect(visibleTo(member(), { ...listed, requires: undefined, open: true })).toBe(true)
  })

  it('hides an item with an empty permission list from everyone but a holder of *', () => {
    const empty = { id: 'i', label: 'nav.item.customers' as const, dest: { view: 'sales' as const }, requires: [] }

    expect(visibleTo(member('sales.read', 'catalog.read'), empty)).toBe(false)
    expect(visibleTo(member('sales.read', 'catalog.read'), { ...empty, requires: undefined, requiresAll: [] })).toBe(false)
    expect(visibleTo(member('*'), empty)).toBe(true)
  })

  it('shows the receipt, issue and transfer entries only to a member who can post and read the warehouse list', () => {
    const posting = ['warehouse.receipt', 'warehouse.issue', 'warehouse.transfer']
    const seen = (user: SessionUser) => idsOf(visibleNavigation(user)).filter((id) => posting.includes(id))

    expect(seen(member('inventory.write', 'inventory.read'))).toEqual(posting)
    expect(seen(member('inventory.write'))).toEqual([]) // the form's warehouse list would answer 403
    expect(seen(member('inventory.read'))).toEqual([]) // read-only: the post would answer 403
    expect(seen(member('*'))).toEqual(posting)
  })

  it('drops a group and a section left with no item', () => {
    const cut = visibleNavigation(member('catalog.read'))

    for (const section of cut) {
      expect(section.groups.length).toBeGreaterThan(0)
      for (const group of section.groups) expect(group.items.length).toBeGreaterThan(0)
    }
    expect(cut.map((section) => section.id)).not.toContain('cash')
  })

  it('shows a member with no permission no section at all', () => {
    expect(visibleNavigation(member())).toEqual([])
    expect(visibleNavigation(null)).toEqual([])
  })

  it('lands on the first visible live item: sales documents when permitted, else the first the member may use, else Home', () => {
    expect(menuOf(visibleNavigation(member('*'))).landing).toEqual({ sectionId: 'sales', itemId: 'sales.documents' })
    expect(menuOf(visibleNavigation(member('sales.read'))).landing).toEqual({ sectionId: 'sales', itemId: 'sales.documents' })
    expect(menuOf(visibleNavigation(member('inventory.read'))).landing).toEqual({ sectionId: 'warehouse', itemId: 'warehouse.stocktaking' })
    expect(menuOf(visibleNavigation(member())).landing).toBeNull()
    expect(firstLiveItem(SECTIONS[0])?.id).toBe('sales.documents')
  })

  it('lands a stock worker on a stock screen, though they may read customers, and keeps a catalog for one with no document screen', () => {
    const stock = member('parties.read', 'catalog.read', 'catalog.write', 'inventory.read', 'inventory.write')
    expect(menuOf(visibleNavigation(stock)).landing).toEqual({ sectionId: 'warehouse', itemId: 'warehouse.receipt' })
    expect(menuOf(visibleNavigation(member('parties.read'))).landing).toEqual({ sectionId: 'sales', itemId: 'sales.customers' })
    expect(menuOf(visibleNavigation(member('payments.read', 'parties.read'))).landing).toEqual({ sectionId: 'sales', itemId: 'sales.receipts' })
  })
})
