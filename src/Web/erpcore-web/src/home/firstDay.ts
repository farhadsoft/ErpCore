import { can, isLimited, type SessionUser } from '../auth/session'
import { fillProducts } from '../catalog/priceSetting/api'
import type { MessageKey } from '../i18n/locale'
import { getJson, withQuery, type PriceList, type Warehouse } from '../journal/api'
import { listMembers } from '../members/api'
import { ProblemError } from '../metadata/api'
import type { NavItem } from '../navigation'
import { getCompany } from '../settings/api'
import { getVatStatus } from '../settings/vatApi'

/*
 * The first-day list on Home (ERPCO-761): what a new company does before it can sell. Whether a line is done is read from the
 * company's data each time, never from its link having been opened.
 */

export type StepId = 'company' | 'shop' | 'products' | 'prices' | 'stock' | 'cashier' | 'sale'

export interface Step {
  id: StepId
  title: MessageKey
  /** The short line under a title while it is not done. */
  hint?: MessageKey
  section: string
  item: string
  /** What doing the line takes, beyond seeing its screen: who lacks one of them is not asked to do it. */
  needs: readonly string[]
}

const STEPS: readonly Step[] = [
  { id: 'company', title: 'home.firstDay.company', section: 'settings', item: 'settings.company', needs: ['identity.company.manage'] },
  { id: 'shop', title: 'home.firstDay.shop', hint: 'home.firstDay.shop.hint', section: 'warehouse', item: 'warehouse.warehouses', needs: ['inventory.write'] },
  { id: 'products', title: 'home.firstDay.products', hint: 'home.firstDay.products.hint', section: 'sales', item: 'sales.products', needs: ['catalog.write'] },
  { id: 'prices', title: 'home.firstDay.prices', hint: 'home.firstDay.prices.hint', section: 'sales', item: 'sales.priceSetting', needs: ['catalog.prices.post'] },
  { id: 'stock', title: 'home.firstDay.stock', hint: 'home.firstDay.stock.hint', section: 'warehouse', item: 'warehouse.opening', needs: ['inventory.opening'] },
  { id: 'cashier', title: 'home.firstDay.cashier', hint: 'home.firstDay.cashier.hint', section: 'settings', item: 'settings.users', needs: ['identity.members.manage'] },
  { id: 'sale', title: 'home.firstDay.sale', hint: 'home.firstDay.sale.hint', section: 'sales', item: 'sales.documents', needs: ['sales.write', 'sales.post'] },
]

/**
 * The lines of a member's list: those whose screen is in their menu and whose work they may do. Without a line of setting up
 * there is no list, so a cashier, who only sells, sees none; nor does a member limited to some shops.
 */
export function stepsFor(user: SessionUser | null, items: readonly NavItem[]): Step[] {
  if (isLimited(user)) return []
  const steps = STEPS.filter((step) => step.needs.every((permission) => can(user, permission)) && items.some((item) => item.id === step.item))
  return steps.some((step) => step.id !== 'sale') ? steps : []
}

export interface Answer {
  done: boolean
  /** A short line the data itself calls for. */
  hint?: MessageKey
}

const filled = (text: string) => text.trim() !== ''

async function hasPostedStock(kind: 'opening' | 'receipt', signal: AbortSignal): Promise<boolean> {
  let cursor: string | null = null
  do {
    const page: { items: { status: string; cancelledAt?: string | null }[]; nextCursor: string | null } = await getJson(
      withQuery('/api/inventory/documents', { kind, limit: 200, cursor }),
      signal,
    )
    if (page.items.some((document) => document.status === 'posted' && !document.cancelledAt)) return true
    cursor = page.nextCursor
  } while (cursor)
  return false
}

/** A product with a price today in any list but the cost one, however the price was set. */
async function hasSalePrice(today: string, signal: AbortSignal): Promise<boolean> {
  const lists = await getJson<PriceList[]>('/api/catalog/price-lists', signal)
  for (const list of lists.filter((one) => one.standardKind !== 'cost')) {
    try {
      // "Copy from this list" answers with the products that have a price in it, and writes nothing.
      const priced = await fillProducts({ mode: 'copy', fromListId: list.id, priceListIds: [list.id], on: today }, signal)
      if (priced.length > 0) return true
    } catch (error) {
      // More priced products than one answer holds: refused as a whole, which says there are prices.
      if (error instanceof ProblemError && error.code === 'catalog.price_setting.invalid' && error.errors['/']) return true
      throw error
    }
  }
  return false
}

const READS: Record<StepId, (today: string, signal: AbortSignal) => Promise<Answer>> = {
  // A document prints an address only with its street and its city.
  company: async (_, signal) => {
    const [{ company }, vat] = await Promise.all([getCompany(signal), getVatStatus(signal)])
    const done =
      filled(company.addressLine1) && filled(company.city) && filled(company.phone) && (!vat.isVatPayer || filled(company.taxId))
    return { done, hint: vat.isVatPayer ? 'home.firstDay.company.hint' : undefined }
  },
  shop: async (_, signal) => {
    const warehouses = await getJson<Warehouse[]>('/api/inventory/warehouses', signal)
    return { done: warehouses.some((warehouse) => warehouse.kind === 'shop' && warehouse.isActive) }
  },
  products: async (_, signal) => {
    const page = await getJson<{ items: unknown[] }>('/api/metadata/records/product?limit=1', signal)
    return { done: page.items.length > 0 }
  },
  prices: async (today, signal) => ({ done: await hasSalePrice(today, signal) }),
  stock: async (_, signal) => ({
    done: (await hasPostedStock('opening', signal)) || (await hasPostedStock('receipt', signal)),
  }),
  cashier: async (_, signal) => {
    const members = await listMembers(signal)
    return { done: members.filter((member) => member.status === 'Active' || member.status === 'Invited').length >= 2 }
  },
  sale: async (_, signal) => {
    const invoices = await getJson<unknown[]>('/api/sales/invoices?kind=invoice&status=posted&limit=1', signal)
    return { done: invoices.length > 0 }
  },
}

/**
 * What the browser remembers per user and company: that the list is over, closed by hand or done; and that a sale price was
 * once found, so that the one read that can be large is not made on every visit.
 */
export type Kept = { closed?: boolean; priced?: boolean }

const keyOf = (userId?: string, tenantId?: string) => `erpcore.first-day.${tenantId ?? ''}.${userId ?? ''}`

export function readKept(userId?: string, tenantId?: string): Kept {
  try {
    const stored = JSON.parse(localStorage.getItem(keyOf(userId, tenantId)) ?? 'null') as Kept | null
    return { closed: stored?.closed === true, priced: stored?.priced === true }
  } catch {
    return {}
  }
}

export function keep(patch: Kept, userId?: string, tenantId?: string): void {
  try {
    localStorage.setItem(keyOf(userId, tenantId), JSON.stringify({ ...readKept(userId, tenantId), ...patch }))
  } catch {
    // Private mode or a full store: the list comes back on the next visit.
  }
}

/** Each line's answer. One read that fails fails them all: the list guesses nothing. */
export async function readSteps(
  steps: readonly Step[],
  today: string,
  priced: boolean,
  signal: AbortSignal,
): Promise<Partial<Record<StepId, Answer>>> {
  const answers = await Promise.all(
    steps.map(async (step) => [step.id, step.id === 'prices' && priced ? { done: true } : await READS[step.id](today, signal)] as const),
  )
  return Object.fromEntries(answers)
}
