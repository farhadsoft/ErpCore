/** Where the search box's hits lead: the menu places it matches itself, and the screen of each kind of record (decision 176). */
import type { IntlShape } from 'react-intl'
import { foldSearch } from '../documents/foldSearch'
import { message, type MessageKey } from '../i18n/locale'
import type { Destination, Section } from '../navigation'

/** The kinds of record `GET /api/search` answers with. */
export type SearchKind =
  | 'customer'
  | 'supplier'
  | 'product'
  | 'order'
  | 'invoice'
  | 'credit_note'
  | 'receipt'
  | 'issue'
  | 'transfer'
  | 'opening'
  | 'count'
  | 'price_document'
  | 'supplier_payment'
  | 'expense'
  | 'money_transfer'
  | 'owner_money'

type KindPlace = {
  /** The menu item whose screen shows this kind: a hit is offered only to a member who sees it. */
  itemId: string
  label: MessageKey
  /** A money record has no page of its own: its hit opens the list at the record's date. */
  byDate?: true
}

export const KIND_PLACES: Record<SearchKind, KindPlace> = {
  customer: { itemId: 'sales.customers', label: 'nav.item.customers' },
  supplier: { itemId: 'purchases.suppliers', label: 'nav.item.suppliers' },
  product: { itemId: 'warehouse.products', label: 'nav.item.products' },
  order: { itemId: 'sales.orders', label: 'nav.item.customerOrders' },
  invoice: { itemId: 'sales.documents', label: 'nav.item.salesDocuments' },
  credit_note: { itemId: 'sales.returns', label: 'nav.item.returns' },
  receipt: { itemId: 'warehouse.receipt', label: 'nav.item.goodsReceipt' },
  issue: { itemId: 'warehouse.issue', label: 'nav.item.goodsIssue' },
  transfer: { itemId: 'warehouse.transfer', label: 'nav.item.transfer' },
  opening: { itemId: 'warehouse.opening', label: 'nav.item.openingStock' },
  count: { itemId: 'warehouse.stocktaking', label: 'nav.item.stocktaking' },
  price_document: { itemId: 'sales.priceSetting', label: 'nav.item.priceSetting' },
  supplier_payment: { itemId: 'cash.supplierPayments', label: 'nav.item.supplierPayments', byDate: true },
  expense: { itemId: 'cash.expenses', label: 'nav.item.expenses', byDate: true },
  money_transfer: { itemId: 'cash.tills', label: 'search.kind.moneyTransfer', byDate: true },
  owner_money: { itemId: 'cash.tills', label: 'ownerMoney.title', byDate: true },
}

/** The section of an item in the member's own menu; `undefined` when the member does not see it. */
export function sectionOf(sections: readonly Section[], itemId: string): string | undefined {
  return sections.find((section) => section.groups.some((group) => group.items.some((item) => item.id === itemId)))?.id
}

const PLAIN: Record<string, string> = { ə: 'e', ş: 's', ç: 'c', ö: 'o', ü: 'u', ğ: 'g' }

/** Lower case with the Azerbaijani letters read as their plain neighbours, so "sifaris" finds "sifariş". */
export function plain(text: string): string {
  return foldSearch(text.normalize('NFC')).replace(/[əşçöüğ]/g, (letter) => PLAIN[letter])
}

export type MenuPlace = { sectionId: string; itemId: string; title: string }

const MENU_HITS = 5

/** The shortest text that is matched against the menu: one letter is in almost every name. */
const MENU_MIN_LENGTH = 2

/**
 * The menu places whose "section > item" holds every typed word, one for each screen (the first in menu order), those whose
 * own name matches before those only their section's name brings. The tree given is the member's own, so a hidden item is
 * never offered.
 */
export function menuPlaces(intl: IntlShape, sections: readonly Section[], query: string): MenuPlace[] {
  const typed = plain(query)
  if (typed.length < MENU_MIN_LENGTH) return []
  const words = typed.split(/\s+/).filter(Boolean)
  const screens = new Set<string>()
  const named: MenuPlace[] = []
  const rest: MenuPlace[] = []
  for (const section of sections) {
    const sectionName = intl.formatMessage(message(section.label))
    for (const item of section.groups.flatMap((group) => group.items)) {
      if (!item.dest || screens.has(screenOf(item.dest))) continue
      const name = intl.formatMessage(message(item.label))
      const text = plain(`${sectionName} ${name}`)
      if (!words.every((word) => text.includes(word))) continue
      screens.add(screenOf(item.dest))
      const list = words.some((word) => plain(name).includes(word)) ? named : rest
      list.push({ sectionId: section.id, itemId: item.id, title: `${sectionName} > ${name}` })
    }
  }
  return [...named, ...rest].slice(0, MENU_HITS)
}

const screenOf = (dest: Destination) => [dest.view, dest.entity, dest.tab, dest.settingsTab].join('/')
