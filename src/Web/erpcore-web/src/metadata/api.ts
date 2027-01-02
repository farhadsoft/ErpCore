import { apiFetch } from '../auth/apiFetch'
import { readProblemBody } from '../auth/problem'
import type { ArticleHolder, DoubleArticle } from '../catalog/articles'
import type { EntityDefinition, FieldErrors, FieldRules, RecordPage, RecordView } from './types'

/** What an `inventory.insufficient_stock` refusal says about itself; the quantities are the wire's decimal strings. */
export interface StockShortage {
  /** Which line is short, so a form can add its unit. */
  productId?: string
  productCode: string
  productName: string
  available: string
  requested: string
  /** Set when one series is short: the figures are that series'. */
  characteristicId?: string
  characteristic?: string
  /** The goods state asked for, when other states of the goods hold stock too; then `otherStates` says which. */
  state?: ShortState
  otherStates?: (ShortState & { quantity: string })[]
  /** Set when a sale was refused: its draft has no number, so it is named by these. */
  sale?: { date: string; warehouse: string; customer?: string }
  /** Which of the lines sent is short, counted from 0; absent for a count or a cancellation, which send none. */
  line?: number
  /** Every short line, this one first, when there are several (decision 174). */
  all?: StockShortage[]
}

/** A goods state as a shortage names it; New is built in and has no id, so the screen words it. */
export interface ShortState {
  id: string | null
  name: string
}

function shortStateOf(entry: unknown): ShortState | undefined {
  const { stateId, stateName } = (entry ?? {}) as { stateId?: unknown; stateName?: unknown }
  return typeof stateName === 'string' && stateName !== '' && stateName.length <= 200
    ? { id: typeof stateId === 'string' && stateId !== '' ? stateId : null, name: stateName }
    : undefined
}

/** The shortage a problem body carries, or undefined when it is another problem or a fact is missing. */
export function shortageOf(body: unknown): StockShortage | undefined {
  const facts = body as { code?: unknown; shortages?: unknown } | null
  if (facts?.code !== 'inventory.insufficient_stock') return undefined
  const first = lineShortOf(facts)
  const entries = Array.isArray(facts.shortages) ? facts.shortages : []
  const all = entries.flatMap((entry: unknown) => lineShortOf(entry) ?? [])
  // A list with a fault in it is not the whole list: the first shortage alone is said then.
  return first && all.length > 1 && all.length === entries.length ? { ...first, all } : first
}

/** One short line's facts, or undefined when one is missing. */
function lineShortOf(facts: unknown): StockShortage | undefined {
  if (typeof facts !== 'object' || facts === null) return undefined
  const { productId, productCode, productName, available, requested, characteristicId, characteristic, line } = facts as Record<
    string,
    unknown
  >
  const { issueDate, warehouseName, customerName } = facts as Record<string, unknown>
  const state = shortStateOf(facts)
  const others = (facts as { otherStates?: unknown }).otherStates
  const otherStates = (Array.isArray(others) ? others : []).flatMap((entry: { quantity?: unknown } | null) => {
    const other = shortStateOf(entry)
    return other && typeof entry?.quantity === 'string' ? [{ ...other, quantity: entry.quantity }] : []
  })
  return typeof productCode === 'string' &&
    typeof productName === 'string' &&
    typeof available === 'string' &&
    typeof requested === 'string'
    ? {
        ...(typeof productId === 'string' && { productId }),
        productCode,
        productName,
        available,
        requested,
        ...(typeof characteristicId === 'string' && typeof characteristic === 'string' && { characteristicId, characteristic }),
        ...(state && { state, otherStates }),
        ...(typeof line === 'number' && Number.isInteger(line) && line >= 0 && { line }),
        ...(typeof issueDate === 'string' &&
          typeof warehouseName === 'string' && {
            sale: { date: issueDate, warehouse: warehouseName, ...(typeof customerName === 'string' && { customer: customerName }) },
          }),
      }
    : undefined
}

/** The products an `inventory.count_moved` refusal names, or undefined for any other problem. */
export function movedOf(body: unknown): string[] | undefined {
  const facts = body as { code?: unknown; products?: unknown } | null
  if (facts?.code !== 'inventory.count_moved' || !Array.isArray(facts.products)) return undefined
  return facts.products.flatMap((product: { productId?: unknown } | null) =>
    typeof product?.productId === 'string' ? [product.productId] : [],
  )
}

/** The documents an opening refusal names as having moved a product, and how many moved it in all, by the product's id. */
export type MovedBy = Record<string, { documents: { kind: string; number: string }[]; count: number }>

const OPENING_MOVED = ['inventory.opening_stock_moved', 'inventory.opening_stock_not_received', 'inventory.opening_cancel_moved']

export function movedByOf(body: unknown): MovedBy | undefined {
  const facts = body as { code?: unknown; products?: unknown } | null
  if (!OPENING_MOVED.some((code) => code === facts?.code) || !Array.isArray(facts?.products)) return undefined
  const moved: MovedBy = {}
  for (const item of facts.products as ({ productId?: unknown; documents?: unknown; documentCount?: unknown } | null)[]) {
    const { productId, documents, documentCount } = item ?? {}
    if (typeof productId !== 'string' || !Array.isArray(documents)) continue
    const named = (documents as ({ kind?: unknown; number?: unknown } | null)[]).flatMap((document) =>
      typeof document?.kind === 'string' && typeof document.number === 'string' && document.number !== ''
        ? [{ kind: document.kind, number: document.number }]
        : [],
    )
    moved[productId] = { documents: named, count: typeof documentCount === 'number' ? documentCount : named.length }
  }
  return moved
}

/** A bound an `inventory.posting_invalid` refusal names: the rule broken and its maximum, as the wire's decimal text. */
export interface InputLimit {
  rule: 'source_key_length' | 'line_count' | 'amount_range' | string
  max: string
}

/** The limit a problem body carries, or undefined when it names none. */
export function limitOf(body: unknown): InputLimit | undefined {
  const limit = (body as { limit?: Partial<Record<keyof InputLimit, unknown>> } | null)?.limit
  return typeof limit?.rule === 'string' && typeof limit.max === 'string' ? { rule: limit.rule, max: limit.max } : undefined
}

/** The codes of a cancelled receipt's refusals that name the products at fault (ERPCO-713). */
const PRODUCT_REFUSALS = [
  'inventory.cancel_not_enough_stock',
  'inventory.cancel_counted_after',
  'inventory.cancel_no_value',
] as const

/** A product a refusal names; the two quantities come with a lack of stock only, as the wire's decimal text. */
export type RefusedProduct = { name: string; unit: string | null; received?: string; available?: string; counts?: CountedOn[] }

/** A stock count that holds a product, by its number and date. */
export type CountedOn = { number: string; date: string }

export type ProductRefusal = { code: (typeof PRODUCT_REFUSALS)[number]; products: RefusedProduct[] }

/** The products a refused cancellation names, or undefined when the problem is another one or any of them is not well formed. */
export function refusedProductsOf(body: unknown): ProductRefusal | undefined {
  const facts = body as { code?: unknown; products?: unknown } | null
  const code = PRODUCT_REFUSALS.find((one) => one === facts?.code)
  if (!code || !Array.isArray(facts?.products) || facts.products.length === 0) return undefined
  const figure = (value: unknown) => typeof value === 'string' && value.length <= 40 && /^-?\d+(\.\d+)?$/.test(value)
  const products: RefusedProduct[] = []
  for (const item of facts.products as ({ [key: string]: unknown } | null)[]) {
    const { productName, productCode, unit, received, available, counts } = item ?? {}
    if (typeof productName !== 'string' || productName === '' || productName.length > 400) return undefined
    const lack = code === 'inventory.cancel_not_enough_stock'
    if (lack && !(figure(received) && figure(available))) return undefined
    products.push({
      // Two products may bear one name: the code tells them apart (decision 174).
      name: typeof productCode === 'string' && productCode !== '' && productCode.length <= 100 ? `${productName}, ${productCode}` : productName,
      unit: typeof unit === 'string' ? unit : null,
      ...(lack ? { received: received as string, available: available as string } : {}),
      ...(code === 'inventory.cancel_counted_after' ? { counts: countsOf(counts) } : {}),
    })
  }
  return { code, products }
}

/** The well-formed counts of a product; a body without them names the products only. */
function countsOf(counts: unknown): CountedOn[] {
  if (!Array.isArray(counts)) return []
  return (counts as ({ number?: unknown; date?: unknown } | null)[]).flatMap((count) => {
    const { number, date } = count ?? {}
    return typeof number === 'string' && number !== '' && number.length <= 128 && typeof date === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(date)
      ? [{ number, date }]
      : []
  })
}

/** A payment to a supplier by its number and date, never its amount. */
export type PaymentName = { number: string; date: string }

/** The payments to reverse before a paid receipt is cancelled, and how many there are in all; only for who may open their list. */
export type PaidBy = { payments: PaymentName[]; count: number }

/** The payments a refused cancellation names, or undefined when it names none or one of them is not well formed. */
function paidByOf(body: unknown): PaidBy | undefined {
  const facts = body as { code?: unknown; payments?: unknown; paymentCount?: unknown } | null
  if (facts?.code !== 'inventory.cancel_paid' || !Array.isArray(facts.payments) || facts.payments.length === 0) return undefined
  // A payment has the same two facts as a count.
  const payments = countsOf(facts.payments)
  if (payments.length !== facts.payments.length) return undefined
  const { paymentCount } = facts
  return { payments, count: typeof paymentCount === 'number' && paymentCount > payments.length ? paymentCount : payments.length }
}

/** What a refused price rule says about itself (GH #841): names as stored, the price and dates as the wire sends them. */
export type PriceFacts =
  | { code: 'sales.price_change_not_allowed'; productCode: string; productName: string; listName: string; listPrice: string; all?: PriceLine[] }
  | { code: 'sales.discount_change_not_allowed'; productCode: string; productName: string; all?: PriceLine[] }
  | { code: 'sales.price_list_missing'; all?: PriceLine[] }
  // The list the member may use; the document has no line to name.
  | { code: 'sales.price_list_change_not_allowed'; listName: string }
  // `all` lists every line refused for its price when there are several, of any price code (decision 174).
  | { code: 'sales.price_not_in_list'; productCode: string; productName: string; listName: string; on: string; all?: PriceLine[] }
  // `date` is the one the document carries.
  | { code: 'sales.price_date_not_allowed'; from: string; to: string; date?: string }
  // A member's own price limit: the lowest price they may sell the product at (plan B).
  | { code: 'sales.price_below_minimum'; productCode?: string; productName: string; lowestPrice: string; all?: PriceLine[] }
  // Not a price rule, but read the same way: a receipt dated on or before a count of one of its products (GH #786).
  // `covered` lists every such line when there are several (decision 174).
  | { code: 'inventory.counted_since'; productCode: string; productName: string; countedOn: string; covered?: PriceLine[] }
  // The same for a receipt dated before a product's opening stock in the warehouse (ERPCO-659).
  | { code: 'inventory.opened_since'; productCode: string; productName: string; openedOn: string; covered?: PriceLine[] }
  // Goods cannot leave stock, or come back, on the earlier date of an invoice or its return credit note (GH #889). `all` lists
  // every such line when there are several, of any of the three codes.
  | (SaleDateFacts & { code: 'inventory.sold_before_count'; countedOn: string; countedToday: boolean })
  | (SaleDateFacts & { code: 'inventory.sold_before_opening'; openedOn: string })
  | (SaleDateFacts & {
      code: 'inventory.short_on_date'
      available: string
      requested: string
      missing: string
      onDate: string
      // The first date from which the stock holds the line; null when no date up to today does.
      enoughFrom: string | null
      state: string | null
      newState: boolean
      receiptByDate: boolean
    })
  | { code: 'identity.period_closed'; closedUntil: string }
  // The same day, met by the posting of a return draft (ERPCO-1070).
  | { code: 'sales.credit_note_period_closed'; closedUntil: string }
  // The same day, met by the cancellation of a goods receipt (ERPCO-713).
  | { code: 'inventory.cancel_period_closed'; closedUntil: string }
  // More cash than the till holds (decision 193); `available` only for a member who may read payments.
  | { code: 'payments.till_not_enough'; shopName: string; amount: string; currency: string; available?: string }
  // The day money is kept here from, and the earliest row that stands before a new one (ERPCO-682).
  | { code: 'payments.before_start_date'; startDate: string }
  | { code: 'payments.start_has_earlier_rows' | 'payments.till_earlier_than_company'; earliest: string }
  // The counter sale (ERPCO-512): which retail buyer, which days a payment may carry, what is still owed.
  | { code: 'sales.retail_buyer_other_shop' | 'sales.retail_buyer_not_offered' | 'payments.retail_buyer_no_debt' | 'payments.retail_buyer_no_advance'; customerName: string }
  | { code: 'sales.retail_payment_date_invalid'; from: string; to: string }
  // A saved draft whose customer was switched off since.
  | { code: 'sales.invoice_customer_off'; customerName: string; fromOrder: boolean }
  | { code: 'payments.retail_buyer_full_amount_required'; owed: string }
  // Not before the latest posted document of its kind and year (decision 117).
  // `lastNumber` is sent when the caller may see the other document.
  | { code: 'sales.issue_date_before_last' | 'sales.credit_note_date_before_last'; lastDate: string; lastNumber?: string }
  // The line numbers of an invoice that are exempt from VAT with no reason stated.
  | { code: 'sales.exemption_basis_missing'; rows: string }
  | { code: 'sales.customer_invalid'; customerName: string }
  // An invoice taken off deletion that sells more than its order has left; `all` lists every such product.
  | { code: 'sales.order_quantity_exceeded'; productName: string; holds: string; left: string; all?: PriceLine[] }
  // The Polish limit on the sale date, and a price list in other money than the documents (GH #1446).
  | { code: 'sales.sale_date_out_of_range'; saleDate: string; issueDate: string; latestSaleDate: string }
  | { code: 'sales.price_list_currency'; listCurrency: string; baseCurrency: string }
  // The dates past the latest a document may carry (ERPCO-1008): only the faulty ones are sent.
  | { code: 'sales.date_too_far'; latestDate: string; orderDate?: string; issueDate?: string; saleDate?: string; dueDate?: string }
  // The most that may still be paid; `date` when the day of the payment sets the limit (ERPCO-712).
  | { code: 'payments.exceeds_outstanding'; most: string; date?: string }
  // An amount with two readings (decision 217): what was written, and what to write in its place.
  | { code: 'payments.amount_mark'; typed: string; whole: string; fraction?: string }
  // The most that may still go back in cash (decision 159); sent only to who may read payments.
  | { code: 'payments.cash_above_taken'; most: string; currency: string }
  // An advance from the old program (ERPCO-1076): which advance, whose, and the invoices it paid or was to pay.
  // `givenBackOn`: the days its money was given back to the customer; a server before 0.1.18 does not send it.
  | { code: 'payments.opening_advance_in_use'; advance: string; customer: string; invoices: string[]; givenBackOn?: string[] }
  | { code: 'payments.opening_advance_other_customer'; advance: string; customer: string; invoice: string; invoiceCustomer: string }
  // `aboveInvoice`: the amount is also more than the invoice still owes.
  | {
      code: 'payments.opening_advance_exceeds_invoice'
      advance: string
      customer: string
      invoice: string
      aboveInvoice: boolean
    }
  | {
      code: 'payments.opening_advance_exceeds_left'
      advance: string
      customer: string
      invoice?: string
      aboveInvoice?: boolean
      cashRefused?: boolean
    }
  // Giving the money back names no invoice. `cashRefused`: cash also needs the right to undo payments.
  | { code: 'payments.opening_advance_cash_right'; advance: string; customer: string; cashRefused: boolean }
  // The code of an account that is missing from the chart or switched off.
  | { code: 'ledger.account_unknown'; account: string }

type SaleDateFacts = {
  productCode: string
  productName: string
  characteristic: string | null
  issueDate: string
  creditNote: boolean
  all?: PriceLine[]
}

/*
 * The longest text taken for each name: twice what the server stores (64, 200 and 100 characters), because JavaScript counts some
 * characters as two. Markup is a legitimate part of a name ("Tube <20 mm>") and is shown as typed: a fact is only ever text.
 */
const name = (max: number) => (value: unknown) => typeof value === 'string' && value !== '' && value.length <= max
const day = (value: unknown) => typeof value === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(value)
const price = (value: unknown) => typeof value === 'string' && value.length <= 40 && /^\d+(\.\d+)?$/.test(value)
const currencyCode = (value: unknown) => typeof value === 'string' && /^[A-Z]{3}$/.test(value)

const flag = (value: unknown) => typeof value === 'boolean'
const optionalFlag = (value: unknown) => value === undefined || flag(value)
const optionalDay = (value: unknown) => value === undefined || day(value)
const signedQuantity = (value: unknown) => typeof value === 'string' && value.length <= 40 && /^-?\d+(\.\d+)?$/.test(value)
const orNull = (valid: (value: unknown) => boolean) => (value: unknown) => value === null || valid(value)
const SALE_DATE_FACTS = { productCode: name(128), productName: name(400), characteristic: orNull(name(400)), issueDate: day, creditNote: flag }

const OLD_ADVANCE = { advance: name(128), customer: name(400) }

const PRICE_FACTS = {
  'inventory.sold_before_count': { ...SALE_DATE_FACTS, countedOn: day, countedToday: flag },
  'inventory.sold_before_opening': { ...SALE_DATE_FACTS, openedOn: day },
  'inventory.short_on_date': {
    ...SALE_DATE_FACTS,
    receiptByDate: flag,
    available: signedQuantity,
    requested: signedQuantity,
    missing: signedQuantity,
    onDate: day,
    enoughFrom: orNull(day),
    state: orNull(name(200)),
    newState: flag,
  },
  'sales.price_change_not_allowed': { productCode: name(128), productName: name(400), listName: name(200), listPrice: price },
  'sales.discount_change_not_allowed': { productCode: name(128), productName: name(400) },
  'sales.price_list_missing': {},
  'sales.price_list_change_not_allowed': { listName: name(200) },
  'sales.price_not_in_list': { productCode: name(128), productName: name(400), listName: name(200), on: day },
  'sales.price_date_not_allowed': { from: day, to: day, date: (value: unknown) => value === undefined || day(value) },
  'sales.price_below_minimum': {
    productCode: (value: unknown) => value === undefined || name(128)(value),
    productName: name(400),
    lowestPrice: price,
  },
  'inventory.counted_since': { productCode: name(128), productName: name(400), countedOn: day },
  'inventory.opened_since': { productCode: name(128), productName: name(400), openedOn: day },
  'identity.period_closed': { closedUntil: day },
  'sales.credit_note_period_closed': { closedUntil: day },
  'inventory.cancel_period_closed': { closedUntil: day },
  'payments.till_not_enough': {
    shopName: name(400),
    amount: price,
    currency: currencyCode,
    available: (value: unknown) => value === undefined || price(value),
  },
  'payments.before_start_date': { startDate: day },
  'payments.start_has_earlier_rows': { earliest: day },
  'payments.till_earlier_than_company': { earliest: day },
  'sales.issue_date_before_last': { lastDate: day, lastNumber: (value: unknown) => value === undefined || name(128)(value) },
  'sales.exemption_basis_missing': { rows: name(4000) },
  'sales.customer_invalid': { customerName: name(400) },
  'sales.order_quantity_exceeded': { productName: name(400), holds: signedQuantity, left: signedQuantity },
  'sales.credit_note_date_before_last': { lastDate: day, lastNumber: (value: unknown) => value === undefined || name(128)(value) },
  'sales.retail_buyer_other_shop': { customerName: name(400) },
  'sales.retail_buyer_not_offered': { customerName: name(400) },
  'payments.retail_buyer_no_debt': { customerName: name(400) },
  'payments.retail_buyer_no_advance': { customerName: name(400) },
  'sales.invoice_customer_off': { customerName: name(400), fromOrder: flag },
  'sales.retail_payment_date_invalid': { from: day, to: day },
  'payments.retail_buyer_full_amount_required': { owed: price },
  'sales.sale_date_out_of_range': { saleDate: day, issueDate: day, latestSaleDate: day },
  'sales.price_list_currency': { listCurrency: currencyCode, baseCurrency: currencyCode },
  'sales.date_too_far': { latestDate: day, orderDate: optionalDay, issueDate: optionalDay, saleDate: optionalDay, dueDate: optionalDay },
  'ledger.account_unknown': { account: name(40) },
  'payments.exceeds_outstanding': { most: price, date: (value: unknown) => value === undefined || day(value) },
  'payments.cash_above_taken': { most: price, currency: currencyCode },
  'payments.opening_advance_in_use': {
    ...OLD_ADVANCE,
    invoices: (value: unknown) => Array.isArray(value) && value.every(name(128)),
    givenBackOn: (value: unknown) => value === undefined || (Array.isArray(value) && value.every(day)),
  },
  'payments.opening_advance_other_customer': { ...OLD_ADVANCE, invoice: name(128), invoiceCustomer: name(400) },
  'payments.opening_advance_exceeds_left': {
    ...OLD_ADVANCE,
    invoice: (value: unknown) => value === undefined || name(128)(value),
    aboveInvoice: optionalFlag,
    cashRefused: optionalFlag,
  },
  'payments.opening_advance_cash_right': { ...OLD_ADVANCE, cashRefused: flag },
  'payments.opening_advance_exceeds_invoice': { ...OLD_ADVANCE, invoice: name(128), aboveInvoice: flag },
  'payments.amount_mark': {
    typed: (value: unknown) => typeof value === 'string' && /^\+?\d{1,3}[.,]\d{3}$/.test(value),
    whole: price,
    fraction: (value: unknown) => value === undefined || price(value),
  },
}

/** One of several lines a refusal lists, counted from 0, with its own facts. */
export type PriceLine = { line: number; price: PriceFacts }

/** Every line the body lists, or undefined when it lists fewer than two or one is not well formed. */
function priceLinesOf(entries: unknown): PriceLine[] | undefined {
  if (!Array.isArray(entries)) return undefined
  const lines = entries.flatMap((entry: { line?: unknown } | null) => {
    const price = priceOf(entry)
    const line = entry?.line
    return price && typeof line === 'number' && Number.isInteger(line) && line >= 0 ? [{ line, price }] : []
  })
  return lines.length > 1 && lines.length === entries.length ? lines : undefined
}

/** The price facts a problem body carries, or undefined when its code has none or any of them is missing or not well formed. */
export function priceOf(body: unknown): PriceFacts | undefined {
  const facts = body as Record<string, unknown> | null
  const code = facts?.code
  if (!facts || typeof code !== 'string' || !Object.hasOwn(PRICE_FACTS, code)) return undefined
  const checks = Object.entries(PRICE_FACTS[code as keyof typeof PRICE_FACTS])
  if (!checks.every(([key, valid]) => valid(facts[key]))) return undefined
  const found = Object.fromEntries([['code', code], ...checks.map(([key]) => [key, facts[key]])]) as PriceFacts
  switch (found.code) {
    case 'inventory.counted_since':
    case 'inventory.opened_since': {
      const covered = priceLinesOf(facts.covered)
      return covered ? { ...found, covered } : found
    }
    case 'sales.order_quantity_exceeded':
    case 'sales.price_change_not_allowed':
    case 'sales.discount_change_not_allowed':
    case 'sales.price_list_missing':
    case 'sales.price_not_in_list':
    case 'sales.price_below_minimum': {
      const all = priceLinesOf(facts.priceLines)
      return all ? { ...found, all } : found
    }
    case 'inventory.sold_before_count':
    case 'inventory.sold_before_opening':
    case 'inventory.short_on_date': {
      const all = priceLinesOf(facts.dateFaults)
      return all ? { ...found, all } : found
    }
    default:
      return found
  }
}

const PRICE_FAULT_KINDS = ['already_set', 'product_marked', 'price_invalid', 'list_currency', 'date_past'] as const

/** One reason a price was not written (decision 174): the row as the server counts it, the product, the list and what to do. */
export type PriceFault = {
  kind: (typeof PRICE_FAULT_KINDS)[number]
  /** 1 for the first row sent; missing when the fault is not about a row. */
  row?: number
  productCode?: string
  productName?: string
  priceListId?: string
  priceListName?: string
  date?: string
  price?: string
  setPrice?: string
  documentId?: string
  documentNumber?: string
  fix?: string
}

const FAULT_TEXTS = [
  ['productCode', name(128)],
  ['productName', name(400)],
  ['priceListId', name(64)],
  ['priceListName', name(200)],
  ['date', day],
  ['price', (value: unknown) => typeof value === 'string' && value.length <= 40 && /^-?\d+(\.\d+)?$/.test(value)],
  ['setPrice', price],
  ['documentId', name(64)],
  ['documentNumber', name(128)],
  ['fix', name(32)],
] as const

/** The facts each kind is worded with; a fault without one of them cannot be said. */
const FAULT_NEEDS: Record<PriceFault['kind'], readonly (keyof PriceFault)[]> = {
  already_set: ['productCode', 'productName', 'priceListId', 'priceListName', 'date', 'setPrice'],
  product_marked: ['productCode', 'productName'],
  price_invalid: ['productCode', 'productName', 'priceListId', 'priceListName'],
  list_currency: ['priceListId', 'priceListName'],
  date_past: ['date'],
}

/** The faults a price refusal or a check carries, or undefined when there is none or one of them is not well formed. */
export function priceFaultsOf(body: unknown): PriceFault[] | undefined {
  const sent = (body as { faults?: unknown } | null)?.faults
  if (!Array.isArray(sent) || sent.length === 0) return undefined
  const faults: PriceFault[] = []
  for (const item of sent as (Record<string, unknown> | null)[]) {
    const kind = PRICE_FAULT_KINDS.find((one) => one === item?.kind)
    if (!item || !kind) return undefined
    const fault: PriceFault = { kind }
    if (typeof item.row === 'number' && Number.isInteger(item.row) && item.row > 0) fault.row = item.row
    for (const [key, valid] of FAULT_TEXTS) if (valid(item[key])) fault[key] = item[key] as string
    if (FAULT_NEEDS[kind].some((key) => fault[key] === undefined)) return undefined
    faults.push(fault)
  }
  return faults
}

/** One of several wrong lines of a refused save: its place from 0, the field, the code of what is wrong and that code's facts. */
export type LineFault = {
  index: number
  field: string
  code: string
  price: PriceFacts | undefined
  /** The largest quantity the line may hold, where it is too large. */
  max: string | undefined
  /** The number, from 1, of the line this one repeats. */
  first: number | undefined
}

/** The wrong lines a refusal lists, or undefined when it lists none or one of them is not well formed. */
function lineFaultsOf(body: unknown): LineFault[] | undefined {
  const sent = (body as { lineFaults?: unknown } | null)?.lineFaults
  if (!Array.isArray(sent) || sent.length === 0) return undefined
  const faults: LineFault[] = []
  for (const item of sent as ({ line?: unknown; field?: unknown; code?: unknown; max?: unknown; first?: unknown } | null)[]) {
    const { line, field, code, max, first } = item ?? {}
    if (typeof line !== 'number' || !Number.isInteger(line) || line < 1) return undefined
    if (typeof field !== 'string' || typeof code !== 'string') return undefined
    faults.push({
      index: line - 1,
      field,
      code,
      price: priceOf(item),
      max: typeof max === 'string' ? max : undefined,
      first: typeof first === 'number' && Number.isInteger(first) && first > 0 ? first : undefined,
    })
  }
  return faults
}

/** A failed metadata call: the problem's status and code, and the messages that belong to single fields. */
export class ProblemError extends Error {
  readonly status: number
  readonly code: string | undefined
  readonly errors: FieldErrors
  readonly shortage: StockShortage | undefined
  readonly rules: FieldRules
  readonly limit: InputLimit | undefined
  /** The 32 hex digits of the answer's trace, when the host sent a valid one (what support looks a failure up by). */
  readonly traceId: string | undefined
  readonly price: PriceFacts | undefined
  /** The products whose stock moved since a count of them was typed. */
  readonly moved: string[] | undefined
  /** What keeps a product's series mark, or the company's switch, where it is. */
  readonly blocked: SeriesBlock | undefined
  /** What is left to pay on a retail invoice whose payment was not that amount; only for who may see payments. */
  readonly toPay: string | undefined
  /** The products that stand in the way of cancelling a receipt. */
  readonly refused: ProductRefusal | undefined
  /** Every reason a price document or a price on the product card was refused. */
  readonly priceFaults: PriceFault[] | undefined
  /** The numbers of the transfers still on the way, which keep a warehouse from being switched off. */
  readonly openTransfers: string[] | undefined
  /** What stands on a price document that was not unposted. */
  readonly held: PriceHolds | undefined
  /** The lines of a credit note that other posted notes have moved since it was drafted. */
  readonly staleLines: StaleLine[] | undefined
  /** The documents that moved the products of a refused opening or its cancel. */
  readonly movedBy: MovedBy | undefined
  /** The products that already carry the article a save was refused for. */
  readonly sameArticle: ArticleTaken | undefined
  /** The articles that are on more than one product, which keep the company's switch off. */
  readonly doubleArticles: ArticleDoubles | undefined
  /** Every wrong line of a save of several, when more than one thing was wrong. */
  readonly lineFaults: LineFault[] | undefined
  /** The name of the customer or supplier that already has a tax ID, for who only adds customers. */
  readonly party: string | undefined
  /** Who already has the code or the tax ID a save was refused for. */
  readonly holder: Holder | undefined
  /** The lines of a draft whose products changed their unit after it was saved. */
  readonly unitLines: UnitLine[] | undefined
  /** The custom field a change in the Studio was refused for. */
  readonly refusedField: RefusedField | undefined
  /** The documents that keep a product's unit as it is. */
  readonly unitUses: UnitUse[] | undefined
  /** The payments that keep a paid receipt from being cancelled. */
  readonly paidBy: PaidBy | undefined

  constructor(
    status: number,
    title: string,
    code: string | undefined,
    errors: FieldErrors,
    shortage?: StockShortage,
    rules: FieldRules = {},
    limit?: InputLimit,
    traceId?: string,
    price?: PriceFacts,
    moved?: string[],
    blocked?: SeriesBlock,
    toPay?: string,
    refused?: ProductRefusal,
    priceFaults?: PriceFault[],
    openTransfers?: string[],
    held?: PriceHolds,
    staleLines?: StaleLine[],
    movedBy?: MovedBy,
    sameArticle?: ArticleTaken,
    doubleArticles?: ArticleDoubles,
    lineFaults?: LineFault[],
    party?: string,
    holder?: Holder,
    unitLines?: UnitLine[],
    refusedField?: RefusedField,
    unitUses?: UnitUse[],
    paidBy?: PaidBy,
  ) {
    super(title)
    this.name = 'ProblemError'
    this.status = status
    this.code = code
    this.errors = errors
    this.shortage = shortage
    this.rules = rules
    this.limit = limit
    this.traceId = traceId
    this.price = price
    this.moved = moved
    this.blocked = blocked
    this.toPay = toPay
    this.refused = refused
    this.priceFaults = priceFaults
    this.openTransfers = openTransfers
    this.held = held
    this.staleLines = staleLines
    this.movedBy = movedBy
    this.sameArticle = sameArticle
    this.doubleArticles = doubleArticles
    this.lineFaults = lineFaults
    this.party = party
    this.holder = holder
    this.unitLines = unitLines
    this.refusedField = refusedField
    this.unitUses = unitUses
    this.paidBy = paidBy
  }
}

/** Who has `code`, which is the tax ID where that is what was taken. */
export type Holder = { code: string; name: string; state: 'marked' | 'inactive' | 'active' }

function holderOf(body: unknown): Holder | undefined {
  const facts = (body ?? {}) as Record<string, unknown>
  const holder = (facts.code === 'parties.tax_id_taken'
    ? { code: facts.taxId, name: facts.party, isActive: facts.partyActive }
    : facts.code === 'catalog.code_taken' || facts.code === 'inventory.warehouse_code_taken'
      ? facts.holder
      : null) as Record<string, unknown> | null | undefined
  if (typeof holder?.code !== 'string' || typeof holder.name !== 'string' || holder.name === '') return undefined
  const state = holder.markedForDeletion === true ? 'marked' : holder.isActive === false ? 'inactive' : 'active'
  return { code: holder.code, name: holder.name, state }
}

/** One line whose product changed its unit: its place from 0, the goods, the unit the quantity was typed in and the unit now. */
export type UnitLine = { line: number; productName: string; was: string; now: string }

function unitLinesOf(body: unknown): UnitLine[] | undefined {
  const { code, unitLines } = (body ?? {}) as { code?: unknown; unitLines?: unknown }
  if (code !== 'sales.line_unit_stale' || !Array.isArray(unitLines) || unitLines.length === 0) return undefined
  const known = unitLines.every(
    (one) =>
      Number.isInteger(one?.line) && one.line >= 0 && typeof one.productName === 'string' && typeof one.was === 'string' && typeof one.now === 'string',
  )
  return known ? unitLines.map(({ line, productName, was, now }: UnitLine) => ({ line, productName, was, now })) : undefined
}

/** A custom field by its name, the type asked for and the one it had before, or the option that records hold. */
export type RefusedField = { name: string; type?: string; earlierType?: string; option?: string }

function refusedFieldOf(body: unknown): RefusedField | undefined {
  const facts = (body as { refusedField?: Record<string, unknown> | null } | null)?.refusedField
  if (typeof facts?.name !== 'string') return undefined
  const known = (value: unknown) => (typeof value === 'string' ? value : undefined)
  return { name: facts.name, type: known(facts.type), earlierType: known(facts.earlierType), option: known(facts.option) }
}

/**
 * The documents of one kind that hold a product's unit; none are listed for a caller who may not read them. `unseen` says that others
 * exist which the caller may not read.
 */
export type UnitUse = {
  kind: string
  documents: { number?: string; date?: string; warehouse?: string; marked: boolean }[]
  more: boolean
  unseen: boolean
}

function unitUsesOf(body: unknown): UnitUse[] | undefined {
  const facts = body as { code?: unknown; uses?: unknown } | null
  if (facts?.code !== 'catalog.unit_in_use' || !Array.isArray(facts.uses) || facts.uses.length === 0) return undefined
  const text = (value: unknown) => (typeof value === 'string' && value !== '' ? value : undefined)
  const uses: UnitUse[] = []
  for (const item of facts.uses as ({ kind?: unknown; documents?: unknown; more?: unknown; unseen?: unknown } | null)[]) {
    const { kind, documents, more, unseen } = item ?? {}
    if (typeof kind !== 'string' || !Array.isArray(documents)) return undefined
    uses.push({
      kind,
      more: more === true,
      unseen: unseen === true,
      documents: (documents as ({ number?: unknown; date?: unknown; warehouse?: unknown; marked?: unknown } | null)[]).map((document) => ({
        number: text(document?.number),
        date: text(document?.date),
        warehouse: text(document?.warehouse),
        marked: document?.marked === true,
      })),
    })
  }
  return uses
}

export type ArticleTaken = { article: string; total: number; products: ArticleHolder[] }
export type ArticleDoubles = { total: number; doubles: DoubleArticle[] }

const holdersOf = (list: unknown): list is ArticleHolder[] =>
  Array.isArray(list) && list.every((one) => typeof one?.id === 'string' && typeof one.code === 'string' && typeof one.name === 'string')

function sameArticleOf(body: unknown): ArticleTaken | undefined {
  const { code, article, total, products } = (body ?? {}) as Partial<ArticleTaken> & { code?: unknown }
  if (code !== 'catalog.article_taken' || typeof article !== 'string' || typeof total !== 'number' || !holdersOf(products)) return undefined
  return { article, total, products }
}

function doubleArticlesOf(body: unknown): ArticleDoubles | undefined {
  const { code, total, doubles } = (body ?? {}) as Partial<ArticleDoubles> & { code?: unknown }
  if (code !== 'catalog.article_doubles' || typeof total !== 'number' || !Array.isArray(doubles)) return undefined
  if (!doubles.every((one) => typeof one?.article === 'string' && typeof one.total === 'number' && holdersOf(one.products))) return undefined
  return { total, doubles }
}

/** The facts of a refusal to stop keeping series: names, order numbers and counts, each only where the server sent it. */
export type SeriesBlock = { values?: string[]; orders?: string[]; orderCount?: number; products?: number }

function seriesBlockOf(body: unknown): SeriesBlock | undefined {
  const facts = body as { values?: unknown; orders?: unknown; orderCount?: unknown; products?: unknown } | null
  const names = (list: unknown) => (Array.isArray(list) && list.every((one) => typeof one === 'string') ? (list as string[]) : undefined)
  const count = (value: unknown) => (typeof value === 'number' ? value : undefined)
  const block = { values: names(facts?.values), orders: names(facts?.orders), orderCount: count(facts?.orderCount), products: count(facts?.products) }
  return Object.values(block).some((fact) => fact !== undefined) ? block : undefined
}

export interface ListQuery {
  where?: unknown[]
  /** Searches every filterable text field. */
  q?: string
  sort?: string
  cursor?: string | null
  limit?: number
  signal?: AbortSignal
}

export function jsonRequest(body: unknown, method: string, signal?: AbortSignal): RequestInit {
  return {
    method,
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
    signal,
  }
}

/** The refusal of one of several short lines, so that it is worded as a single shortage is. */
export const oneShort = (cause: ProblemError, shortage: StockShortage) =>
  new ProblemError(cause.status, cause.message, cause.code, {}, shortage)

/** The refusal of one of several lines with a changed unit, so that it is worded as a single one is. */
export const oneUnit = (cause: ProblemError, unitLine: UnitLine) => {
  const one = new ProblemError(cause.status, cause.message, cause.code, {})
  return Object.assign(one, { unitLines: [unitLine] })
}

/** The lines refused for their price, when there are several (decision 174). */
export const priceLines = (cause: unknown): PriceLine[] | undefined =>
  cause instanceof ProblemError && cause.price && 'all' in cause.price ? cause.price.all : undefined

/** The refusal of one of several lines, so that it is worded as a single one is. */
export const onePrice = (cause: ProblemError, price: PriceFacts) =>
  new ProblemError(cause.status, cause.message, price.code, {}, undefined, {}, undefined, undefined, price)

/**
 * The one reader of a failed response for every API file: the problem's status, code, field messages, facts and trace id, and
 * nothing else of the body (see `auth/problem.ts`).
 */
export async function readProblem(response: Response): Promise<ProblemError> {
  const { status, title, code, traceId, body } = await readProblemBody(response)
  const errors = status < 500 && typeof body?.errors === 'object' && body.errors !== null ? (body.errors as FieldErrors) : {}
  const fieldRules = typeof body?.fieldRules === 'object' && body.fieldRules !== null ? (body.fieldRules as FieldRules) : {}
  return new ProblemError(status, title, code, errors, shortageOf(body), fieldRules, limitOf(body), traceId, priceOf(body), movedOf(body), seriesBlockOf(body), toPayOf(body), refusedProductsOf(body), priceFaultsOf(body), openTransfersOf(body), priceHoldsOf(body), staleLinesOf(body), movedByOf(body), sameArticleOf(body), doubleArticlesOf(body), lineFaultsOf(body), partyOf(body), holderOf(body), unitLinesOf(body), refusedFieldOf(body), unitUsesOf(body), paidByOf(body))
}

/** How many posted documents stand on a price document, the rows of it they took, and the rows of each named one (from 0). */
export interface PriceHolds {
  total: number
  rows: { line: number; productName: string }[]
  blockers: { id: string; lines: number[] }[]
}

function priceHoldsOf(body: unknown): PriceHolds | undefined {
  const { total, rows, blockers } = (body ?? {}) as Partial<PriceHolds>
  if (typeof total !== 'number' || !Array.isArray(rows) || !Array.isArray(blockers)) return undefined
  return {
    total,
    rows: rows
      .filter((row) => typeof row?.line === 'number')
      .map((row) => ({ line: row.line, productName: typeof row.productName === 'string' ? row.productName : '' })),
    blockers: blockers.filter((one) => typeof one?.id === 'string' && Array.isArray(one.lines)),
  }
}

function partyOf(body: unknown): string | undefined {
  const name = (body as { party?: unknown } | null)?.party
  return typeof name === 'string' && name !== '' ? name : undefined
}

function openTransfersOf(body: unknown): string[] | undefined {
  const numbers = (body as { documents?: unknown } | null)?.documents
  return Array.isArray(numbers) && numbers.length > 0 && numbers.every((one) => typeof one === 'string') ? numbers : undefined
}

/** One line of a refused posting: the row from 1, the goods and, when known, the credit note that moved it. */
export type StaleLine = { row: number; productName: string; number?: string; notGoods?: true }

// A posting names the note that moved a line, or refuses as stale; a save's refusal of typed figures does neither.
function staleLinesOf(body: unknown): StaleLine[] | undefined {
  const { code, faults } = (body ?? {}) as { code?: unknown; faults?: unknown }
  if (!Array.isArray(faults) || faults.length === 0) return undefined
  const lines: StaleLine[] = []
  for (const fault of faults as ({ code?: unknown; row?: unknown; productName?: unknown; number?: unknown } | null)[]) {
    const { code: own, row, productName, number } = fault ?? {}
    if (typeof row !== 'number' || !Number.isInteger(row) || row < 1 || typeof productName !== 'string') return undefined
    lines.push({
      row,
      productName,
      ...(typeof number === 'string' && number !== '' ? { number } : {}),
      // A service on an old draft: no other note moved it, so it has words of its own.
      ...(own === 'sales.credit_not_goods' ? { notGoods: true as const } : {}),
    })
  }
  return code === 'sales.credit_stale' || lines.some((line) => line.number !== undefined) ? lines : undefined
}

function toPayOf(body: unknown): string | undefined {
  const toPay = (body as { toPay?: unknown } | null)?.toPay
  return typeof toPay === 'string' ? toPay : undefined
}

export async function readJson<T>(response: Response): Promise<T> {
  if (!response.ok) throw await readProblem(response)
  return (await response.json()) as T
}

export async function getDefinition(entity: string, signal?: AbortSignal): Promise<EntityDefinition> {
  return readJson<EntityDefinition>(await apiFetch(`/api/metadata/entities/${entity}`, { signal }))
}

export async function listRecords(entity: string, query: ListQuery = {}): Promise<RecordPage> {
  const params = new URLSearchParams()
  if (query.where?.length) params.set('where', JSON.stringify(query.where))
  if (query.q) params.set('q', query.q)
  if (query.sort) params.set('sort', query.sort)
  if (query.cursor) params.set('cursor', query.cursor)
  params.set('limit', String(query.limit ?? 25))
  return readJson<RecordPage>(
    await apiFetch(`/api/metadata/records/${entity}?${params.toString()}`, { signal: query.signal }),
  )
}

export async function getRecord(entity: string, id: string, signal?: AbortSignal): Promise<RecordView> {
  return readJson<RecordView>(await apiFetch(`/api/metadata/records/${entity}/${id}`, { signal }))
}

/** Sets or removes a product's deletion mark; `isActive` is not touched. */
export async function setProductDeletionMark(id: string, marked: boolean): Promise<void> {
  const action = marked ? 'mark-for-deletion' : 'unmark-for-deletion'
  const response = await apiFetch(`/api/catalog/products/${id}/${action}`, { method: 'POST' })
  if (!response.ok) throw await readProblem(response)
}

export async function createRecord(
  entity: string,
  data: Record<string, unknown>,
  signal?: AbortSignal,
): Promise<RecordView> {
  return readJson<RecordView>(
    await apiFetch(`/api/metadata/records/${entity}`, jsonRequest({ data }, 'POST', signal)),
  )
}

export async function updateRecord(
  entity: string,
  id: string,
  version: number,
  data: Record<string, unknown>,
  signal?: AbortSignal,
): Promise<RecordView> {
  return readJson<RecordView>(
    await apiFetch(`/api/metadata/records/${entity}/${id}`, jsonRequest({ version, data }, 'PUT', signal)),
  )
}
