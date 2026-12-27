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
}

/** The shortage a problem body carries, or undefined when it is another problem or a fact is missing. */
export function shortageOf(body: unknown): StockShortage | undefined {
  const facts = body as Partial<Record<keyof StockShortage | 'code', unknown>> | null
  if (facts?.code !== 'inventory.insufficient_stock') return undefined
  const { productId, productCode, productName, available, requested, characteristicId, characteristic } = facts as Record<string, unknown>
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
  | { code: 'sales.price_date_not_allowed'; from: string; to: string }
  // A member's own price limit: the lowest price they may sell the product at (plan B).
  | { code: 'sales.price_below_minimum'; productName: string; lowestPrice: string }
  // Not a price rule, but read the same way: a receipt dated on or before a count of one of its products (GH #786).
  | { code: 'inventory.counted_since'; productCode: string; productName: string; countedOn: string }
  // The same for a receipt dated before a product's opening stock in the warehouse (ERPCO-659).
  | { code: 'inventory.opened_since'; productCode: string; productName: string; openedOn: string }
  | { code: 'identity.period_closed'; closedUntil: string }
  // The same day, met by the cancellation of a goods receipt (ERPCO-713).
  | { code: 'inventory.cancel_period_closed'; closedUntil: string }
  // The day money is kept here from, and the earliest row that stands before a new one (ERPCO-682).
  | { code: 'payments.before_start_date'; startDate: string }
  | { code: 'payments.start_has_earlier_rows' | 'payments.till_earlier_than_company'; earliest: string }
  // Not before the latest posted document of its kind and year (decision 117).
  | { code: 'sales.issue_date_before_last' | 'sales.credit_note_date_before_last'; lastDate: string }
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
  'sales.price_date_not_allowed': { from: day, to: day },
  'sales.price_below_minimum': { productName: name(400), lowestPrice: price },
  'inventory.counted_since': { productCode: name(128), productName: name(400), countedOn: day },
  'inventory.opened_since': { productCode: name(128), productName: name(400), openedOn: day },
  'identity.period_closed': { closedUntil: day },
  'inventory.cancel_period_closed': { closedUntil: day },
  'payments.before_start_date': { startDate: day },
  'payments.start_has_earlier_rows': { earliest: day },
  'payments.till_earlier_than_company': { earliest: day },
  'sales.issue_date_before_last': { lastDate: day },
  'sales.credit_note_date_before_last': { lastDate: day },
  'payments.exceeds_outstanding': { most: price, date: (value: unknown) => value === undefined || day(value) },
}

/** The price facts a problem body carries, or undefined when its code has none or any of them is missing or not well formed. */
export function priceOf(body: unknown): PriceFacts | undefined {
  const facts = body as Record<string, unknown> | null
  const code = facts?.code
  if (!facts || typeof code !== 'string' || !Object.hasOwn(PRICE_FACTS, code)) return undefined
  const checks = Object.entries(PRICE_FACTS[code as keyof typeof PRICE_FACTS])
  if (!checks.every(([key, valid]) => valid(facts[key]))) return undefined
  return Object.fromEntries([['code', code], ...checks.map(([key]) => [key, facts[key]])]) as PriceFacts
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
  /** The products that stand in the way of cancelling a receipt. */
  readonly refused: ProductRefusal | undefined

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
    refused?: ProductRefusal,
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
    this.refused = refused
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

/**
 * The one reader of a failed response for every API file: the problem's status, code, field messages, facts and trace id, and
 * nothing else of the body (see `auth/problem.ts`).
 */
export async function readProblem(response: Response): Promise<ProblemError> {
  const { status, title, code, traceId, body } = await readProblemBody(response)
  const errors = status < 500 && typeof body?.errors === 'object' && body.errors !== null ? (body.errors as FieldErrors) : {}
  const fieldRules = typeof body?.fieldRules === 'object' && body.fieldRules !== null ? (body.fieldRules as FieldRules) : {}
  return new ProblemError(status, title, code, errors, shortageOf(body), fieldRules, limitOf(body), traceId, priceOf(body), movedOf(body), seriesBlockOf(body), refusedProductsOf(body))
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
