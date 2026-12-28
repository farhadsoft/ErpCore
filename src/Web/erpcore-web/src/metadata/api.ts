import { apiFetch } from '../auth/apiFetch'
import { readProblemBody } from '../auth/problem'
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
export type RefusedProduct = { name: string; unit: string | null; received?: string; available?: string }

export type ProductRefusal = { code: (typeof PRODUCT_REFUSALS)[number]; products: RefusedProduct[] }

/** The products a refused cancellation names, or undefined when the problem is another one or any of them is not well formed. */
export function refusedProductsOf(body: unknown): ProductRefusal | undefined {
  const facts = body as { code?: unknown; products?: unknown } | null
  const code = PRODUCT_REFUSALS.find((one) => one === facts?.code)
  if (!code || !Array.isArray(facts?.products) || facts.products.length === 0) return undefined
  const figure = (value: unknown) => typeof value === 'string' && value.length <= 40 && /^-?\d+(\.\d+)?$/.test(value)
  const products: RefusedProduct[] = []
  for (const item of facts.products as ({ [key: string]: unknown } | null)[]) {
    const { productName, unit, received, available } = item ?? {}
    if (typeof productName !== 'string' || productName === '' || productName.length > 400) return undefined
    const lack = code === 'inventory.cancel_not_enough_stock'
    if (lack && !(figure(received) && figure(available))) return undefined
    products.push({
      name: productName,
      unit: typeof unit === 'string' ? unit : null,
      ...(lack ? { received: received as string, available: available as string } : {}),
    })
  }
  return { code, products }
}

/** What a refused price rule says about itself (GH #841): names as stored, the price and dates as the wire sends them. */
export type PriceFacts =
  | { code: 'sales.price_change_not_allowed'; productCode: string; productName: string; listName: string; listPrice: string }
  | { code: 'sales.price_not_in_list'; productCode: string; productName: string; listName: string; on: string }
  // `date` is the one the document carries.
  | { code: 'sales.price_date_not_allowed'; from: string; to: string; date?: string }
  // A member's own price limit: the lowest price they may sell the product at (plan B).
  | { code: 'sales.price_below_minimum'; productCode?: string; productName: string; lowestPrice: string }
  // Not a price rule, but read the same way: a receipt dated on or before a count of one of its products (GH #786).
  // `covered` lists every such line when there are several (decision 174).
  | { code: 'inventory.counted_since'; productCode: string; productName: string; countedOn: string; covered?: CoveredLine[] }
  // The same for a receipt dated before a product's opening stock in the warehouse (ERPCO-659).
  | { code: 'inventory.opened_since'; productCode: string; productName: string; openedOn: string; covered?: CoveredLine[] }
  | { code: 'identity.period_closed'; closedUntil: string }
  // The same day, met by the cancellation of a goods receipt (ERPCO-713).
  | { code: 'inventory.cancel_period_closed'; closedUntil: string }
  // The day money is kept here from, and the earliest row that stands before a new one (ERPCO-682).
  | { code: 'payments.before_start_date'; startDate: string }
  | { code: 'payments.start_has_earlier_rows' | 'payments.till_earlier_than_company'; earliest: string }
  // The counter sale (ERPCO-512): which retail buyer, which days a payment may carry, what is still owed.
  | { code: 'sales.retail_buyer_other_shop' | 'sales.retail_buyer_not_offered' | 'payments.retail_buyer_no_debt'; customerName: string }
  | { code: 'sales.retail_payment_date_invalid'; from: string; to: string }
  | { code: 'payments.retail_buyer_full_amount_required'; owed: string }
  // Not before the latest posted document of its kind and year (decision 117).
  // `lastNumber` is sent for a credit note, when the caller may see the other one.
  | { code: 'sales.issue_date_before_last' | 'sales.credit_note_date_before_last'; lastDate: string; lastNumber?: string }
  // The most that may still be paid; `date` when the day of the payment sets the limit (ERPCO-712).
  | { code: 'payments.exceeds_outstanding'; most: string; date?: string }

/*
 * The longest text taken for each name: twice what the server stores (64, 200 and 100 characters), because JavaScript counts some
 * characters as two. Markup is a legitimate part of a name ("Tube <20 mm>") and is shown as typed: a fact is only ever text.
 */
const name = (max: number) => (value: unknown) => typeof value === 'string' && value !== '' && value.length <= max
const day = (value: unknown) => typeof value === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(value)
const price = (value: unknown) => typeof value === 'string' && value.length <= 40 && /^\d+(\.\d+)?$/.test(value)

const PRICE_FACTS = {
  'sales.price_change_not_allowed': { productCode: name(128), productName: name(400), listName: name(200), listPrice: price },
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
  'inventory.cancel_period_closed': { closedUntil: day },
  'payments.before_start_date': { startDate: day },
  'payments.start_has_earlier_rows': { earliest: day },
  'payments.till_earlier_than_company': { earliest: day },
  'sales.issue_date_before_last': { lastDate: day },
  'sales.credit_note_date_before_last': { lastDate: day, lastNumber: (value: unknown) => value === undefined || name(128)(value) },
  'sales.retail_buyer_other_shop': { customerName: name(400) },
  'sales.retail_buyer_not_offered': { customerName: name(400) },
  'payments.retail_buyer_no_debt': { customerName: name(400) },
  'sales.retail_payment_date_invalid': { from: day, to: day },
  'payments.retail_buyer_full_amount_required': { owed: price },
  'payments.exceeds_outstanding': { most: price, date: (value: unknown) => value === undefined || day(value) },
}

/** A receipt's line that a later count or opening stock already covers, counted from 0. */
export type CoveredLine = { line: number; price: PriceFacts }

/** Every covered line the body lists, or undefined when it lists none or one is not well formed. */
function coveredOf(entries: unknown): CoveredLine[] | undefined {
  if (!Array.isArray(entries)) return undefined
  const covered = entries.flatMap((entry: { line?: unknown } | null) => {
    const price = priceOf(entry)
    const line = entry?.line
    return price && typeof line === 'number' && Number.isInteger(line) && line >= 0 ? [{ line, price }] : []
  })
  return covered.length > 1 && covered.length === entries.length ? covered : undefined
}

/** The price facts a problem body carries, or undefined when its code has none or any of them is missing or not well formed. */
export function priceOf(body: unknown): PriceFacts | undefined {
  const facts = body as Record<string, unknown> | null
  const code = facts?.code
  if (!facts || typeof code !== 'string' || !Object.hasOwn(PRICE_FACTS, code)) return undefined
  const checks = Object.entries(PRICE_FACTS[code as keyof typeof PRICE_FACTS])
  if (!checks.every(([key, valid]) => valid(facts[key]))) return undefined
  const found = Object.fromEntries([['code', code], ...checks.map(([key]) => [key, facts[key]])]) as PriceFacts
  if (found.code !== 'inventory.counted_since' && found.code !== 'inventory.opened_since') return found
  const covered = coveredOf(facts.covered)
  return covered ? { ...found, covered } : found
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
  }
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

/**
 * The one reader of a failed response for every API file: the problem's status, code, field messages, facts and trace id, and
 * nothing else of the body (see `auth/problem.ts`).
 */
export async function readProblem(response: Response): Promise<ProblemError> {
  const { status, title, code, traceId, body } = await readProblemBody(response)
  const errors = status < 500 && typeof body?.errors === 'object' && body.errors !== null ? (body.errors as FieldErrors) : {}
  const fieldRules = typeof body?.fieldRules === 'object' && body.fieldRules !== null ? (body.fieldRules as FieldRules) : {}
  return new ProblemError(status, title, code, errors, shortageOf(body), fieldRules, limitOf(body), traceId, priceOf(body), movedOf(body), seriesBlockOf(body), toPayOf(body), refusedProductsOf(body), priceFaultsOf(body), openTransfersOf(body), priceHoldsOf(body), staleLinesOf(body))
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
