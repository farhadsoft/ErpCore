import { describe, expect, it } from 'vitest'
import type { SessionUser } from './auth/session'
import { ALL_ITEMS, firstLiveItem, isCashier, menuOf, SECTIONS, visibleNavigation, visibleTo, type Destination } from './navigation'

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
  'dayTotal',
  'employees',
  'expenseArticles',
  'expenses',
  'goodsIssue',
  'goodsOnTheWay',
  'goodsReceipt',
  'goodsTransfer',
  'incomeByProduct',
  'members',
  'monthEnd',
  'movements',
  'oldPriceSales',
  'openingMoney',
  'openingStock',
  'orderShipments',
  'orders',
  'payables',
  'payments',
  'postingFailures',
  'priceLists',
  'priceSetting',
  'records:customer',
  'records:product',
  'records:supplier',
  'reports:receivables',
  'reports:sales',
  'reports:stock',
  'returns',
  'sales',
  'salesByProduct',
  'settings:company',
  'settings:formats',
  'stocktaking',
  'studio:customer',
  'supplierPayments',
  'tills',
  'transferDifferences',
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
    expect(menu.map((section) => section.id)).toEqual(['sales', 'purchases', 'warehouse', 'cash', 'reports', 'settings'])
    expect(menu[1].groups.map((group) => group.id)).toEqual(['purchases.documents', 'purchases.catalogs', 'purchases.reports'])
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

  it('shows the receipt, issue and transfer entries to every member who reads stock, and to no other', () => {
    const posting = ['warehouse.receipt', 'warehouse.issue', 'warehouse.transfer']
    const seen = (user: SessionUser) => idsOf(visibleNavigation(user)).filter((id) => posting.includes(id))

    expect(seen(member('inventory.write', 'inventory.read'))).toEqual(posting)
    expect(seen(member('inventory.write'))).toEqual([]) // the list and the form's warehouse list would answer 403
    expect(seen(member('inventory.read'))).toEqual(posting) // read-only: decision 210
    expect(seen(member('catalog.read', 'sales.read'))).toEqual([])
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
    expect(menuOf(visibleNavigation(member('inventory.read'))).landing).toEqual({ sectionId: 'warehouse', itemId: 'warehouse.receipt' })
    expect(menuOf(visibleNavigation(member())).landing).toBeNull()
    expect(firstLiveItem(SECTIONS[0])?.id).toBe('sales.documents')
  })

  it('leads to the delivery from purchases too, by the same rights, and lands nobody there (ERPCO-1039)', () => {
    const delivery = (user: SessionUser) => idsOf(visibleNavigation(user)).filter((id) => id.endsWith('.receipt'))

    expect(delivery(member('inventory.read'))).toEqual(['purchases.receipt', 'warehouse.receipt'])
    expect(delivery(member('parties.read', 'catalog.read'))).toEqual([])
    expect(menuOf(visibleNavigation(member('inventory.read'))).landing).toEqual({ sectionId: 'warehouse', itemId: 'warehouse.receipt' })

    // A click on the section starts at its own screens, and at the delivery only where there is nothing else.
    const opens = (user: SessionUser) => firstLiveItem(visibleNavigation(user).find((section) => section.id === 'purchases')!)?.id
    expect(opens(member('parties.read', 'inventory.read'))).toBe('purchases.suppliers')
    expect(opens(member('inventory.read'))).toBe('purchases.receipt')
  })

  it('lands a stock worker on a stock screen, though they may read customers, and keeps a catalog for one with no document screen', () => {
    const stock = member('parties.read', 'catalog.read', 'catalog.write', 'inventory.read', 'inventory.write')
    expect(menuOf(visibleNavigation(stock)).landing).toEqual({ sectionId: 'warehouse', itemId: 'warehouse.receipt' })
    expect(menuOf(visibleNavigation(member('parties.read'))).landing).toEqual({ sectionId: 'sales', itemId: 'sales.customers' })
    expect(menuOf(visibleNavigation(member('payments.read', 'parties.read'))).landing).toEqual({ sectionId: 'sales', itemId: 'sales.receipts' })
  })
})

/* GH #893: "Stock balances" is one menu word with two screens. The report needs `reporting.stock`; without it a member who
 * reads stock and the catalog gets the look-up screen, under Sales and Warehouse only. */
describe('the menu of a cashier (ERPCO-1026)', () => {
  const cashier = ['parties.read', 'catalog.read', 'inventory.read', 'sales.read', 'sales.write', 'payments.read']
  const idle = ['purchases.receipt', 'purchases.suppliers', 'warehouse.receipt', 'warehouse.issue', 'warehouse.stocktaking']
  const menuFor = (user: SessionUser) => menuOf(visibleNavigation(user), isCashier(user))

  it('does not list the screens a cashier can do nothing on', () => {
    const listed = idsOf(menuFor(member(...cashier)).sections)

    expect(listed.filter((id) => idle.includes(id))).toEqual([])
    expect(listed).toContain('warehouse.transfer')
  })

  it('still opens their documents, as from a report', () => {
    const openable = menuFor(member(...cashier)).items.map((item) => item.id)

    expect(openable).toEqual(expect.arrayContaining(idle))
  })

  it('lists them for a cashier who may write there, and for a member who is no cashier', () => {
    expect(idsOf(menuFor(member(...cashier, 'inventory.write', 'parties.write')).sections)).toEqual(expect.arrayContaining(idle))
    expect(idsOf(menuFor(member(...cashier, 'reporting.sales')).sections)).toEqual(expect.arrayContaining(idle))
  })
})

describe('stock balances', () => {
  const stockItems = (user: SessionUser) =>
    menuOf(visibleNavigation(user))
      .items.filter((item) => item.label === 'nav.item.stockBalances')
      .map((item) => [item.id, item.dest && key(item.dest)])

  it('keeps the report for a member who has it, whatever else the member reads', () => {
    for (const user of [member('reporting.stock', 'inventory.read', 'catalog.read'), member('*')]) {
      expect(stockItems(user)).toEqual([
        ['sales.stock', 'reports:stock'],
        ['warehouse.stock', 'reports:stock'],
        ['reports.stock', 'reports:stock'],
      ])
    }
  })

  it('opens the look-up screen for a member who reads stock and the catalog without the report', () => {
    expect(stockItems(member('inventory.read', 'catalog.read'))).toEqual([
      ['sales.stock', 'stockLookup'],
      ['warehouse.stock', 'stockLookup'],
    ])
  })

  it('shows no item to a member who lacks one of the two reads', () => {
    expect(stockItems(member('inventory.read', 'sales.read'))).toEqual([])
    expect(stockItems(member('catalog.read', 'sales.read'))).toEqual([])
  })
})

describe('income by product (ERPCO-601)', () => {
  const income = (user: SessionUser) => idsOf(visibleNavigation(user)).filter((id) => id.endsWith('.income'))

  it('is under Sales and in Reports, and only for a member with both the sales report and the costs', () => {
    expect(income(member('reporting.sales', 'inventory.cost.read'))).toEqual(['sales.income', 'reports.income'])
    expect(income(member('reporting.sales'))).toEqual([])
    expect(income(member('inventory.cost.read', 'inventory.read'))).toEqual([])
  })
})

describe('sales by product (ERPCO-601)', () => {
  const byProduct = (user: SessionUser) => idsOf(visibleNavigation(user)).filter((id) => id.endsWith('.byProduct'))

  it('is under Sales and in Reports for a member with the sales report, without the right to read costs', () => {
    expect(byProduct(member('reporting.sales'))).toEqual(['sales.byProduct', 'reports.byProduct'])
    expect(byProduct(member('inventory.cost.read', 'inventory.read'))).toEqual([])
  })
})

describe('expenses (ERPCO-145)', () => {
  const cash = (user: SessionUser) =>
    menuOf(visibleNavigation(user))
      .items.filter((item) => item.id.startsWith('cash.'))
      .map((item) => [item.id, item.dest && key(item.dest)])

  it('opens the whole list for a member who may record the company\'s expenses', () => {
    const all = [
      ['cash.tills', 'tills'],
      ['cash.expenses', 'expenses'],
      ['cash.supplierPayments', 'supplierPayments'],
      ['cash.openingMoney', 'openingMoney'],
    ]
    expect(cash(member('payments.out'))).toEqual(all)
    expect(cash(member('payments.out', 'payments.shop_expense'))).toEqual(all)
  })

  it('opens the own shop\'s expenses for a shop manager, and nothing for a seller', () => {
    expect(cash(member('sales.read', 'payments.write', 'payments.shop_expense'))).toEqual([['cash.expenses', 'shopExpenses']])
    expect(cash(member('sales.read', 'payments.write'))).toEqual([])
  })

  it('shows the articles to who keeps them, with or without the right to see every expense', () => {
    expect(cash(member('payments.out', 'payments.articles')).map(([id]) => id)).toEqual([
      'cash.tills',
      'cash.expenses',
      'cash.supplierPayments',
      'cash.openingMoney',
      'cash.expenseArticles',
    ])
    expect(cash(member('payments.articles'))).toEqual([['cash.expenseArticles', 'expenseArticles']])
    expect(cash(member('payments.out')).map(([id]) => id)).not.toContain('cash.expenseArticles')
  })
})

describe('what we owe suppliers (ERPCO-712)', () => {
  const ids = (user: SessionUser) => idsOf(visibleNavigation(user))

  it('asks for the right to see costs for "Whom we owe", and for money out for both screens', () => {
    expect(ids(member('payments.out'))).toContain('cash.supplierPayments')
    expect(ids(member('payments.out'))).not.toContain('purchases.payables')
    expect(ids(member('inventory.cost.read'))).not.toContain('purchases.payables')
    expect(ids(member('payments.out', 'inventory.cost.read'))).toContain('purchases.payables')
    expect(ids(member('inventory.cost.read'))).not.toContain('cash.supplierPayments')
  })
})

/* A member limited to some shops (GH #620): what the server refuses them is not in the menu. */
describe('the menu of a member limited to some shops', () => {
  const limited = (...permissions: string[]): SessionUser => ({ ...member(...permissions), restrictLocations: true, warehouseIds: ['w-1'] })
  const viewsOf = (user: SessionUser) =>
    new Set(visibleNavigation(user).flatMap((section) => section.groups.flatMap((group) => group.items.map((item) => key(item.dest!)))))

  it('has no reports, dashboard, accounting, user list, audit log or opening stock', () => {
    const everyRight = ALL_ITEMS.flatMap((item) => [...[item.requires ?? []].flat(), ...(item.requiresAll ?? [])])
    const views = viewsOf(limited(...new Set(everyRight)))

    for (const refused of [
      'accountCard',
      'accounts',
      'payables',
      'supplierPayments',
      'audit',
      'dashboard',
      'expenseArticles',
      'incomeByProduct',
      'members',
      'openingMoney',
      'openingStock',
      'postingFailures',
      'reports:receivables',
      'reports:sales',
      'reports:stock',
      'salesByProduct',
      'trialBalance',
    ]) {
      expect(views.has(refused), refused).toBe(false)
    }
    // The screens the server filters to the own shops stay.
    for (const kept of ['sales', 'orders', 'payments', 'expenses', 'tills', 'movements', 'stocktaking', 'goodsTransfer', 'warehouses', 'employees']) {
      expect(views.has(kept), kept).toBe(true)
    }
  })

  it('keeps the stock look-up by product, which the server leaves open (plan decision 4)', () => {
    const views = viewsOf(limited('inventory.read', 'catalog.read'))

    expect(views.has('stockLookup')).toBe(true)
  })

  it('does not change the menu of a member who is not limited', () => {
    const rights = ['inventory.read', 'reporting.stock', 'identity.users.read']

    expect(viewsOf({ ...member(...rights), restrictLocations: false, warehouseIds: [] })).toEqual(viewsOf(member(...rights)))
  })
})

/* ERPCO-809: the day total has its own menu line. */
describe('day total', () => {
  const sales = (user: SessionUser) => menuOf(visibleNavigation(user)).items.map((item) => item.id)

  it('stands right after payment receipts, for whoever reads payments', () => {
    const items = sales(member('payments.read'))
    expect(items[items.indexOf('sales.receipts') + 1]).toBe('sales.dayTotal')
    expect(sales(member('sales.read'))).not.toContain('sales.dayTotal')
  })
})
