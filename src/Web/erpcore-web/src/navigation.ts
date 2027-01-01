/** The app's views: there is no router; the shell swaps one view at a time (the design's own model). */
import { can, type SessionUser, isLimited } from './auth/session'
import type { MessageKey } from './i18n/locale'

export type View =
  | 'dashboard'
  | 'records'
  | 'reports'
  | 'incomeByProduct'
  | 'salesByProduct'
  | 'monthEnd'
  | 'trialBalance'
  | 'accountCard'
  | 'postingFailures'
  | 'sales'
  | 'returns'
  | 'orders'
  | 'oldPriceSales'
  | 'payments'
  | 'dayTotal'
  | 'movements'
  | 'stockLookup'
  | 'goodsReceipt'
  | 'goodsIssue'
  | 'goodsTransfer'
  | 'goodsOnTheWay'
  | 'orderShipments'
  | 'transferDifferences'
  | 'openingStock'
  | 'warehouses'
  | 'stocktaking'
  | 'units'
  | 'vatRates'
  | 'priceLists'
  | 'priceSetting'
  | 'studio'
  | 'audit'
  | 'employees'
  | 'expenseArticles'
  | 'expenses'
  | 'shopExpenses'
  | 'tills'
  | 'openingMoney'
  | 'payables'
  | 'supplierPayments'
  | 'members'
  | 'accounts'
  | 'settings'

/** The report tabs a sub-menu item can open directly (`ReportsPage` `initialTab`). */
export type ReportTab = 'sales' | 'stock' | 'receivables'

/** The tabs of the Settings page (`SettingsPage` `initialTab`). */
export type SettingsTab = 'company' | 'legal' | 'formats' | 'tax' | 'warehouse' | 'prices' | 'products' | 'session'

/** Where a live item leads. An item without a destination is a screen still being built: it is not shown. */
export type Destination = {
  view: View
  /** The catalog entity of a `records` or `studio` view. */
  entity?: string
  /** The report tab of a `reports` view. */
  tab?: ReportTab
  /** The tab of the `settings` view. */
  settingsTab?: SettingsTab
}

export type NavItem = {
  /** Unique across the whole tree, so the shell can name the current item (a destination such as Products appears in several sections). */
  id: string
  label: MessageKey
  dest?: Destination
  /**
   * What a member needs to see this item: one permission, or a list of which any one is enough. It is the permission the item's own
   * list endpoint asks for, so a member who sees an item can use it. Presentation only: the host checks every call (AC2-15).
   */
  requires?: string | readonly string[]
  /**
   * The item needs every one of these (a posting form that also reads a list: `inventory.write` and `inventory.read`). It is
   * an alternative to `requires`, never combined with it; an empty list shows the item to no one but `*`.
   */
  requiresAll?: readonly string[]
  /** The item needs no permission. */
  open?: true
  /**
   * The screen the same item opens for a member who does not see it by the rule above but holds every one of these
   * permissions: one menu word, a screen that fits what the member may read.
   */
  otherwise?: { dest: Destination; requiresAll: readonly string[] }
  /** A cashier without this right has nothing to do on the screen: the menu does not list it for them (ERPCO-1026). */
  cashierNeeds?: string
  /** Set for such a member: left out of the drawn menu, while a document of its kind still opens from a report. */
  unlisted?: true
  /** A second line to a screen that belongs to another section: neither sign-in nor a click on the section starts there. */
  secondDoor?: true
}

export type NavGroup = {
  id: string
  label: MessageKey
  items: readonly NavItem[]
}

export type Section = {
  id: string
  label: MessageKey
  groups: readonly NavGroup[]
}

const customers: Destination = { view: 'records', entity: 'customer' }
const suppliers: Destination = { view: 'records', entity: 'supplier' }
const products: Destination = { view: 'records', entity: 'product' }
const salesReport: Destination = { view: 'reports', tab: 'sales' }
const stockReport: Destination = { view: 'reports', tab: 'stock' }
const receivablesReport: Destination = { view: 'reports', tab: 'receivables' }
const warehouses: Destination = { view: 'warehouses' }

/** Sales by product, under Sales and in the Reports section, with the sales report's right. */
function salesByProductItem(id: string): NavItem {
  return item(id, 'nav.item.salesByProduct', { view: 'salesByProduct' }, 'reporting.sales')
}

/** Income by product, under Sales and in the Reports section: it needs the sales report's right and the right to read costs. */
function incomeItem(id: string): NavItem {
  return itemAll(id, 'nav.item.incomeByProduct', { view: 'incomeByProduct' }, 'reporting.sales', 'inventory.cost.read')
}

/** Without the stock report, a member who reads stock and the catalog looks a product's quantities up (GH #893). */
const stockLookup: NonNullable<NavItem['otherwise']> = {
  dest: { view: 'stockLookup' },
  requiresAll: ['inventory.read', 'catalog.read'],
}

/** "Stock balances" under Sales and Warehouse; the Reports section keeps the report alone. */
function stockItem(id: string): NavItem {
  return { ...item(id, 'nav.item.stockBalances', stockReport, 'reporting.stock'), otherwise: stockLookup }
}

/** The same item, listed for a cashier only when they also hold `permission`. */
function forCashierWith(permission: string, listed: NavItem): NavItem {
  return { ...listed, cashierNeeds: permission }
}

/** A live item a member needs every one of `permissions` for (the form posts and also reads a list). */
function itemAll(id: string, label: MessageKey, dest: Destination, ...permissions: readonly string[]): NavItem {
  return { id, label, dest, requiresAll: permissions }
}

function item(id: string, label: MessageKey, dest?: Destination, requires?: string | readonly string[]): NavItem {
  return { id, label, dest, requires }
}

/**
 * The six sections of the approved design (UI redesign v1), in its order, each with its sub-menu groups; "Əsas" (home) is not a
 * section. There is no catalogs section: a catalog sits in the sections that use it.
 * This list alone says what is ready: an item with a destination has a screen. An item without one is nowhere on screen, and a
 * section or group holding no other disappears with it (GH #883). The next module only gives its item a destination here.
 * Labels are catalog message ids, so every locale names the same items.
 */
export const SECTIONS: readonly Section[] = [
  {
    id: 'sales',
    label: 'nav.section.sales',
    groups: [
      {
        id: 'sales.documents',
        label: 'nav.group.documents',
        items: [
          item('sales.documents', 'nav.item.salesDocuments', { view: 'sales' }, 'sales.read'),
          item('sales.orders', 'nav.item.customerOrders', { view: 'orders' }, 'sales.read'),
          item('sales.receipts', 'nav.item.paymentReceipts', { view: 'payments' }, 'payments.read'),
          // A tab of the receipts with a line of its own (ERPCO-809): the end of the day is looked for by its name.
          item('sales.dayTotal', 'dayTotal.tab', { view: 'dayTotal' }, 'payments.read'),
          item('sales.returns', 'nav.item.returns', { view: 'returns' }, 'sales.read'),
          item('sales.oldPriceSales', 'nav.item.oldPriceSales', { view: 'oldPriceSales' }, 'sales.price.override'),
        ],
      },
      {
        id: 'sales.catalogs',
        label: 'nav.section.catalogs',
        items: [
          item('sales.customers', 'nav.item.customers', customers, 'parties.read'),
          item('sales.products', 'nav.item.products', products, 'catalog.read'),
          item('sales.prices', 'nav.item.priceLists', { view: 'priceLists' }, 'catalog.read'),
          // Drafting needs a catalog write, so a seller, who only reads prices, is not shown it (GH #775).
          item('sales.priceSetting', 'nav.item.priceSetting', { view: 'priceSetting' }, 'catalog.write'),
        ],
      },
      {
        id: 'sales.reports',
        label: 'nav.section.reports',
        items: [
          item('sales.analysis', 'nav.item.salesAnalysis', salesReport, 'reporting.sales'),
          item('sales.receivables', 'nav.item.receivables', receivablesReport, 'reporting.receivables'),
          stockItem('sales.stock'),
          salesByProductItem('sales.byProduct'),
          incomeItem('sales.income'),
        ],
      },
    ],
  },
  {
    id: 'purchases',
    label: 'nav.section.purchases',
    groups: [
      {
        id: 'purchases.documents',
        label: 'nav.group.documents',
        items: [
          // The delivery is bought goods coming in, so purchases lead to it as the warehouse does (decision 222).
          {
            ...forCashierWith('inventory.write', item('purchases.receipt', 'nav.item.goodsReceipt', { view: 'goodsReceipt' }, 'inventory.read')),
            secondDoor: true,
          },
          item('purchases.documents', 'nav.item.purchaseDocuments'),
          item('purchases.orders', 'nav.item.supplierOrders'),
          item('purchases.returns', 'nav.item.supplierReturns'),
        ],
      },
      {
        id: 'purchases.catalogs',
        label: 'nav.section.catalogs',
        items: [
          forCashierWith('parties.write', item('purchases.suppliers', 'nav.item.suppliers', suppliers, 'parties.read')),
          item('purchases.products', 'nav.item.products', products, 'catalog.read'),
        ],
      },
      {
        id: 'purchases.reports',
        label: 'nav.section.reports',
        items: [
          // The debt is made of what goods cost, so it asks for the right to see costs as well.
          itemAll('purchases.payables', 'nav.item.payables', { view: 'payables' }, 'payments.out', 'inventory.cost.read'),
          item('purchases.analysis', 'nav.item.purchaseAnalysis'),
        ],
      },
    ],
  },
  {
    id: 'warehouse',
    label: 'nav.section.warehouse',
    groups: [
      {
        id: 'warehouse.documents',
        label: 'nav.group.documents',
        items: [
          forCashierWith('inventory.write', item('warehouse.receipt', 'nav.item.goodsReceipt', { view: 'goodsReceipt' }, 'inventory.read')),
          forCashierWith('inventory.write', item('warehouse.issue', 'nav.item.goodsIssue', { view: 'goodsIssue' }, 'inventory.read')),
          item('warehouse.transfer', 'nav.item.transfer', { view: 'goodsTransfer' }, 'inventory.read'),
          item('warehouse.orderShipments', 'nav.item.orderShipments', { view: 'orderShipments' }, 'sales.order_transfer'),
          item('warehouse.onTheWay', 'nav.item.goodsOnTheWay', { view: 'goodsOnTheWay' }, 'inventory.read'),
          forCashierWith('inventory.write', item('warehouse.stocktaking', 'nav.item.stocktaking', { view: 'stocktaking' }, 'inventory.read')),
          itemAll('warehouse.opening', 'nav.item.openingStock', { view: 'openingStock' }, 'inventory.opening', 'inventory.read'),
        ],
      },
      {
        id: 'warehouse.catalogs',
        label: 'nav.section.catalogs',
        items: [
          item('warehouse.products', 'nav.item.products', products, 'catalog.read'),
          item('warehouse.warehouses', 'nav.item.warehouses', warehouses, 'inventory.read'),
          item('warehouse.units', 'nav.item.units', { view: 'units' }, 'catalog.read'),
        ],
      },
      {
        id: 'warehouse.reports',
        label: 'nav.section.reports',
        items: [
          stockItem('warehouse.stock'),
          item('warehouse.movements', 'nav.item.stockMovements', { view: 'movements' }, 'inventory.read'),
          item('warehouse.transferDifferences', 'nav.item.transferDifferences', { view: 'transferDifferences' }, 'inventory.read'),
        ],
      },
    ],
  },
  {
    id: 'cash',
    label: 'nav.section.cash',
    groups: [
      {
        id: 'cash.documents',
        label: 'nav.group.documents',
        items: [
          item('cash.tills', 'nav.item.tills', { view: 'tills' }, 'payments.out'),
          // Without the right to the company's expenses, a shop manager gets the shop's own (decision 133).
          {
            ...item('cash.expenses', 'nav.item.expenses', { view: 'expenses' }, 'payments.out'),
            otherwise: { dest: { view: 'shopExpenses' }, requiresAll: ['payments.shop_expense'] },
          },
          item('cash.supplierPayments', 'nav.item.supplierPayments', { view: 'supplierPayments' }, 'payments.out'),
          // Who may enter the figures is asked on the screen; an accountant reads them.
          item('cash.openingMoney', 'nav.item.openingMoney', { view: 'openingMoney' }, 'payments.out'),
          item('cash.receipt', 'nav.item.cashReceipt'),
          item('cash.payment', 'nav.item.cashPayment'),
          item('cash.statements', 'nav.item.bankStatements'),
        ],
      },
      {
        id: 'cash.catalogs',
        label: 'nav.section.catalogs',
        items: [
          item('cash.expenseArticles', 'nav.item.expenseArticles', { view: 'expenseArticles' }, 'payments.articles'),
          item('cash.desks', 'nav.item.cashDesks'),
          item('cash.accounts', 'nav.item.bankAccounts'),
        ],
      },
      {
        id: 'cash.reports',
        label: 'nav.section.reports',
        items: [item('cash.flow', 'nav.item.cashFlow')],
      },
    ],
  },
  {
    id: 'reports',
    label: 'nav.section.reports',
    groups: [
      {
        id: 'reports.sales',
        label: 'nav.section.sales',
        items: [
          item('reports.analysis', 'nav.item.salesAnalysis', salesReport, 'reporting.sales'),
          item('reports.receivables', 'nav.item.receivables', receivablesReport, 'reporting.receivables'),
          salesByProductItem('reports.byProduct'),
          incomeItem('reports.income'),
        ],
      },
      {
        id: 'reports.warehouse',
        label: 'nav.section.warehouse',
        items: [item('reports.stock', 'nav.item.stockBalances', stockReport, 'reporting.stock')],
      },
      {
        id: 'reports.accounting',
        label: 'nav.section.accounting',
        items: [
          item('reports.monthEnd', 'nav.item.monthEnd', { view: 'monthEnd' }, 'ledger.read'),
          item('reports.trialBalance', 'nav.item.trialBalance', { view: 'trialBalance' }, 'ledger.read'),
          item('reports.accountCard', 'nav.item.accountCard', { view: 'accountCard' }, 'ledger.read'),
          item('reports.postingFailures', 'nav.item.postingFailures', { view: 'postingFailures' }, 'ledger.read'),
        ],
      },
      {
        id: 'reports.overview',
        label: 'nav.group.overview',
        items: [item('reports.dashboard', 'nav.item.dashboard', { view: 'dashboard' }, 'reporting.dashboard')],
      },
    ],
  },
  {
    id: 'settings',
    label: 'nav.section.settings',
    groups: [
      {
        id: 'settings.system',
        label: 'nav.group.system',
        items: [
          item('settings.studio', 'nav.studio', { view: 'studio', entity: 'customer' }, 'metadata.definitions.manage'),
          item('settings.company', 'nav.item.company', { view: 'settings', settingsTab: 'company' }, 'identity.company.manage'),
          item('settings.formats', 'nav.item.formats', { view: 'settings', settingsTab: 'formats' }, 'identity.formats.manage'),
          item('settings.users', 'nav.item.usersRoles', { view: 'members' }, 'identity.members.read'),
          item('settings.employees', 'nav.item.employees', { view: 'employees' }, 'identity.employees.manage'),
          item('settings.audit', 'nav.item.audit', { view: 'audit' }, 'audit.entries.read'),
        ],
      },
      {
        id: 'settings.accounting',
        label: 'nav.section.accounting',
        items: [
          item('settings.accounts', 'nav.item.accounts', { view: 'accounts' }, 'ledger.read'),
          item('settings.vat', 'nav.item.vatRates', { view: 'vatRates' }, 'catalog.vat.manage'),
        ],
      },
    ],
  },
]

/** The studio's entities (the topbar picker is gone, so the studio page carries its own choice). */
export const STUDIO_ENTITIES: readonly string[] = ['customer', 'supplier', 'product']

/** Every item of every section, flat. */
export const ALL_ITEMS: readonly NavItem[] = SECTIONS.flatMap((section) =>
  section.groups.flatMap((group) => group.items),
)

/**
 * The first item of a section that has a destination (what a click on the section opens), or undefined. A second door to another
 * section's screen is taken only when the member has nothing else there (ERPCO-1039).
 */
export function firstLiveItem(section: Section): NavItem | undefined {
  const live = section.groups.flatMap((group) => group.items).filter((candidate) => candidate.dest !== undefined)
  return live.find((candidate) => !candidate.secondDoor) ?? live.at(0)
}

/**
 * The one switch point of "the menu follows permissions" (AC2-15, GH #626). Today the answer is always yes, for every company:
 * D13 hides what a member could not use anyway, and the owner's question Q-A (a company setting, off for existing companies) is
 * open. When it is answered, the setting is read here and nowhere else.
 */
function menuFollowsPermissions(): boolean {
  return true
}

/** The screens whose figures or settings are the whole company's: the host refuses them to a member limited to some shops (GH #620). */
const COMPANY_WIDE: ReadonlySet<Destination['view']> = new Set([
  'accountCard',
  'accounts',
  'audit',
  'dashboard',
  'expenseArticles',
  'incomeByProduct',
  'members',
  'monthEnd',
  'openingMoney',
  'openingStock',
  'payables',
  'postingFailures',
  'reports',
  'salesByProduct',
  'supplierPayments',
  'trialBalance',
])

/** Whether a member sees an item: a holder of `*` sees all, otherwise an open item, or one whose permission (any of `requires`, or all of `requiresAll`) the member holds. */
export function visibleTo(user: SessionUser | null, candidate: NavItem): boolean {
  if (can(user, '*')) return true
  if (candidate.dest !== undefined && isLimited(user) && COMPANY_WIDE.has(candidate.dest.view)) return false
  if (candidate.open) return true
  if (candidate.requiresAll !== undefined) {
    return candidate.requiresAll.length > 0 && candidate.requiresAll.every((permission) => can(user, permission)) // [] must not pass `every`
  }
  if (candidate.requires === undefined) return false
  const needed = typeof candidate.requires === 'string' ? [candidate.requires] : candidate.requires
  return needed.some((permission) => can(user, permission))
}

/**
 * The menu a member may see: the items that have a screen (GH #883) and that the member's permissions allow; a group or section
 * left with no item disappears. It is presentation only (R1): a hidden item is not a control, and the host checks every call.
 */
export function visibleNavigation(user: SessionUser | null): readonly Section[] {
  const cashier = isCashier(user)
  const shown = (candidate: NavItem): NavItem[] => {
    if (candidate.dest === undefined) return []
    if (cashier && candidate.cashierNeeds && !can(user, candidate.cashierNeeds)) {
      if (!menuFollowsPermissions() || visibleTo(user, candidate)) return [{ ...candidate, unlisted: true }]
    }
    if (!menuFollowsPermissions() || visibleTo(user, candidate)) return [candidate]
    const { otherwise, ...rest } = candidate
    if (!otherwise?.requiresAll.every((permission) => can(user, permission))) return []
    return [{ ...rest, dest: otherwise.dest, requires: undefined, requiresAll: otherwise.requiresAll }]
  }
  return SECTIONS.map((section) => ({
    ...section,
    groups: section.groups
      .map((group) => ({ ...group, items: group.items.flatMap(shown) }))
      .filter((group) => group.items.length > 0),
  })).filter((section) => section.groups.length > 0)
}

/** What every reader of the menu needs from the tree it was given. */
export type Menu = {
  sections: readonly Section[]
  /** Every item of the sections, flat. */
  items: readonly NavItem[]
  /**
   * Where the member lands after sign-in: the first document screen in menu order (sales documents when permitted), else the first
   * live item, or null for Home. A catalog of an earlier section does not come before the member's own documents (GH #1005).
   * A cashier lands on Home (GH #1640).
   */
  landing: { sectionId: string; itemId: string } | null
}

/** Sells and has no sales report: the cashier, by rights and not by the name of a role (GH #1640). */
export function isCashier(user: SessionUser | null): boolean {
  return can(user, 'sales.write') && !can(user, 'reporting.sales')
}

export function menuOf(sections: readonly Section[], cashier = false): Menu {
  const live = sections.flatMap((section) =>
    section.groups.flatMap((group) =>
      group.items
        .filter((candidate) => candidate.dest !== undefined)
        .map((candidate) => ({
          sectionId: section.id,
          itemId: candidate.id,
          // "Goods on the way" reads the transfers and is empty for a company that moves in one step: nobody starts there.
          document: group.id === `${section.id}.documents` && candidate.dest?.view !== 'goodsOnTheWay' && !candidate.secondDoor,
        })),
    ),
  )
  const first = cashier ? undefined : (live.find((entry) => entry.document) ?? live.at(0))
  const listed = sections
    .map((section) => ({
      ...section,
      groups: section.groups
        .map((group) => ({ ...group, items: group.items.filter((candidate) => !candidate.unlisted) }))
        .filter((group) => group.items.length > 0),
    }))
    .filter((section) => section.groups.length > 0)
  return {
    sections: listed,
    items: sections.flatMap((candidate) => candidate.groups.flatMap((group) => group.items)),
    landing: first ? { sectionId: first.sectionId, itemId: first.itemId } : null,
  }
}
