import { apiFetch } from '../auth/apiFetch'
import { getJson, withQuery } from '../journal/api'
import type { PeriodRange } from '../journal/period'
import type { JournalPage } from '../journal/useJournal'
import { readProblem } from '../metadata/api'
import type { PaymentMethod } from '../sales/payments'

/* The cash in the tills, and the money the company started with (`/api/payments`). Every amount is a decimal string. */

/** One shop's cash; without a warehouse, the cash recorded for no shop. */
export type Till = {
  warehouseId: string | null
  name: string | null
  active: boolean
  /** The day its opening cash counts from; null until that is entered. */
  startDate: string | null
  /** May be below zero. */
  balance: string
  hasMoney: boolean
}

/** `total` and the ledger's `bookBalance` are the whole company's: null for a member limited to some shops. */
export type TillList = { rows: Till[]; total: string | null; bookBalance: string | null; currency: string }

/** The company's today in a till. `now` is the start and the lines after it. */
export type TillDay = {
  date: string
  start: string
  sales: string
  returned: string
  advancesIn: string
  advancesBack: string
  expenses: string
  supplierPayments: string
  /** Moved in less moved out; between the tills added up here it cancels out. */
  transfers: string
  /** What the owner put in less what the owner took. */
  ownerMoney: string
  now: string
  /** What the ledger has no entry for yet, and how it moves the till. */
  waiting: { count: number; amount: string }
  currency: string
}

export type Opening = {
  id: string
  method: 'cash' | 'bank'
  warehouseId: string | null
  warehouseName: string | null
  date: string
  /** A reversal carries a minus. */
  amount: string
  currency: string
  reversesId: string | null
  reversedById: string | null
  reason: string | null
  books: 'posted' | 'pending' | 'failed'
}

export type Openings = { startDate: string | null; currency: string; rows: Opening[] }

export const listTills = (signal: AbortSignal) => getJson<TillList>('/api/payments/tills', signal)

/** One count of a till (decision 208). `difference` is counted less expected; a count is never changed. */
export type TillCountRow = {
  id: string
  warehouseId: string | null
  warehouseName: string | null
  date: string
  counted: string
  expected: string
  difference: string
  currency: string
  reason: string | null
  /** True for the person who counted, while a difference has no reason. */
  canGiveReason: boolean
  createdAt: string
  createdBy: string
}

/** Saves the count; what the program expects comes back with it, and never goes from here. */
export const countTill = (input: { warehouseId?: string; counted: string }, idempotencyKey: string) =>
  send<TillCountRow>('POST', '/api/payments/till-counts', input, idempotencyKey)

export const giveCountReason = (id: string, reason: string, idempotencyKey: string) =>
  send<TillCountRow>('POST', `/api/payments/till-counts/${encodeURIComponent(id)}/reason`, { reason }, idempotencyKey)

/** The counts of one till, newest first; without a warehouse, every count the member may see. */
export async function listTillCounts(
  warehouseId: string | null,
  cursor: string | null,
  signal: AbortSignal,
): Promise<JournalPage<TillCountRow>> {
  const response = await apiFetch(withQuery('/api/payments/till-counts', { warehouseId, cursor }), { signal })
  if (!response.ok) throw await readProblem(response)
  return { ...((await response.json()) as { rows: TillCountRow[] }), next: response.headers.get('Next-Cursor') }
}

/** A shop's till by its id, `null` for the cash of no shop, `undefined` for all of them together. */
export const readTillDay = (warehouseId: string | null | undefined, signal: AbortSignal) =>
  getJson<TillDay>(withQuery('/api/payments/tills/today', warehouseId === null ? { noShop: 'true' } : { warehouseId }), signal)

/** Today in one shop's till, for the end of that shop's day: the server answers a limited member for their own shops only. */
export const readShopTill = (warehouseId: string, signal: AbortSignal) =>
  getJson<TillDay>(withQuery('/api/payments/day-totals/till', { warehouseId }), signal)

export const readOpenings = (signal: AbortSignal) => getJson<Openings>('/api/payments/openings', signal)

async function send<T>(method: 'POST' | 'PUT', url: string, body: unknown, idempotencyKey?: string): Promise<T> {
  const response = await apiFetch(url, {
    method,
    headers: { 'Content-Type': 'application/json', ...(idempotencyKey && { 'Idempotency-Key': idempotencyKey }) },
    body: JSON.stringify(body),
  })
  if (!response.ok) throw await readProblem(response)
  return (await response.json()) as T
}

export const saveStartDate = (date: string) =>
  send<{ startDate: string }>('PUT', '/api/payments/openings/start-date', { date })

/** The bank, and cash of no shop, take the company's start date: only a shop's till sends its own. */
export type OpeningInput = { method: 'cash' | 'bank'; amount: string; date?: string; warehouseId?: string }

export const recordOpening = (input: OpeningInput, idempotencyKey: string) =>
  send<Opening>('POST', '/api/payments/openings', input, idempotencyKey)

/** Adds the opposite row on the figure's own date, so none is sent. */
export const reverseOpening = (id: string, reason: string, idempotencyKey: string) =>
  send<Opening>('POST', `/api/payments/openings/${encodeURIComponent(id)}/reverse`, { reason }, idempotencyKey)

/** What a customer already owed on the company's start date. */
export type OpeningDebt = {
  id: string
  customerId: string
  customerName: string
  /** The old document's number. */
  number: string
  documentDate: string
  dueDate: string | null
  /** The day it is booked on: the start date. */
  entryDate: string
  amount: string
  paid: string
  remaining: string
  currency: string
  books: 'posted' | 'pending' | 'failed'
}

export type OpeningDebtInput = { customerId: string; number: string; documentDate: string; amount: string; dueDate?: string }

/** The debts that are not taken back, the oldest document first. */
export const readOpeningDebts = (signal?: AbortSignal, customerId?: string) =>
  getJson<{ rows: OpeningDebt[] }>(withQuery('/api/payments/opening-debts', { customerId }), signal)

/** The company's country: old debts are entered in Azerbaijan and Ukraine only. */
export const readCountry = (signal: AbortSignal) =>
  getJson<{ countryCode?: string }>('/api/identity/company', signal).then((company) => company.countryCode ?? '')

/** All the lines or none. */
export const recordOpeningDebts = (lines: OpeningDebtInput[], key: string) =>
  send<{ rows: OpeningDebt[] }>('POST', '/api/payments/opening-debts', { lines }, key)

export const reverseOpeningDebt = (id: string, reason: string, key: string) =>
  send<OpeningDebt>('POST', `/api/payments/opening-debts/${id}/reverse`, { reason }, key)

/** Money of an old advance that an invoice was paid with, and that was not taken back. */
export type OpeningAdvanceUse = { id: string; invoiceId: string; invoiceNumber: string; date: string; amount: string }

/** Money of an old advance that was given back to the customer, and whose giving back stands. */
export type OpeningAdvanceGiveBack = { id: string; date: string; method: PaymentMethod; amount: string; warehouseId: string | null }

/** What a customer had paid in advance before the company started here, for goods not yet delivered. */
export type OpeningAdvance = {
  id: string
  customerId: string
  customerName: string
  /** The old document's number, or the words the server puts where the old books have none. */
  number: string
  documentDate: string
  /** The day it is booked on: the start date. */
  entryDate: string
  amount: string
  /** The amount less its uses. */
  left: string
  uses: OpeningAdvanceUse[]
  /** Left out by a server older than this page. */
  giveBacks?: OpeningAdvanceGiveBack[]
  currency: string
  books: 'posted' | 'pending' | 'failed'
}

export type OpeningAdvanceInput = { customerId: string; amount: string; number?: string; documentDate?: string }

/** The advances that are not taken back, the oldest document first. */
export const readOpeningAdvances = (signal?: AbortSignal, customerId?: string) =>
  getJson<{ rows: OpeningAdvance[] }>(withQuery('/api/payments/opening-advances', { customerId }), signal)

/** Gives money of the advance back to its customer. The server dates it; its undo is `reverseAdvance`. */
export const giveBackOpeningAdvance = (
  id: string,
  input: { method: PaymentMethod; amount: string; reason: string; warehouseId?: string },
  key: string,
) => send<{ id: string }>('POST', `/api/payments/opening-advances/${encodeURIComponent(id)}/refunds`, input, key)

/** Pays a posted invoice of the advance's own customer. No till and no bank changes; the server dates it. */
export const payFromOpeningAdvance = (id: string, input: { invoiceId: string; amount: string }, key: string) =>
  send<{ id: string }>('POST', `/api/payments/opening-advances/${encodeURIComponent(id)}/uses`, input, key)

/** All the lines or none. */
export const recordOpeningAdvances = (lines: OpeningAdvanceInput[], key: string) =>
  send<{ rows: OpeningAdvance[] }>('POST', '/api/payments/opening-advances', { lines }, key)

export const reverseOpeningAdvance = (id: string, reason: string, key: string) =>
  send<OpeningAdvance>('POST', `/api/payments/opening-advances/${id}/reverse`, { reason }, key)

/** Money is moved between the tills and the bank; a card is not a place of its own here. */
export type MoveMethod = 'cash' | 'bank'

type Move = {
  id: string
  number: string
  date: string
  /** An undo carries a minus. */
  amount: string
  currency: string
  comment: string | null
  reversesId: string | null
  reversedById: string | null
  reason: string | null
  createdAt: string
}

/** Money moved from one place to another. Cash without a warehouse is the cash of no shop. */
export type Transfer = Move & {
  fromMethod: MoveMethod
  fromWarehouseId: string | null
  fromWarehouseName: string | null
  toMethod: MoveMethod
  toWarehouseId: string | null
  toWarehouseName: string | null
  /** `none`: between two tills there is no accounting entry to make. */
  books: 'posted' | 'pending' | 'failed' | 'none'
}

/** What the owner put in or took out. The amount is positive either way. */
export type OwnerMoney = Move & {
  direction: 'in' | 'out'
  method: MoveMethod
  warehouseId: string | null
  warehouseName: string | null
  books: 'posted' | 'pending' | 'failed'
}

export const listTransfers = async (range: PeriodRange, warehouseId: string | null, signal: AbortSignal) =>
  (await getJson<{ rows: Transfer[] }>(withQuery('/api/payments/transfers', { ...range, warehouseId }), signal)).rows

export const listOwnerMoney = async (range: PeriodRange, warehouseId: string | null, signal: AbortSignal) =>
  (await getJson<{ rows: OwnerMoney[] }>(withQuery('/api/payments/owner-money', { ...range, warehouseId }), signal)).rows

export type TransferInput = {
  date?: string
  fromMethod: MoveMethod
  toMethod: MoveMethod
  /** A decimal string with a dot, never a JSON number. */
  amount: string
  fromWarehouseId?: string
  /** The cash recorded without a shop, where the company has shops. */
  fromNoShop?: true
  toWarehouseId?: string
  comment?: string
}

export type OwnerMoneyInput = {
  date?: string
  direction: 'in' | 'out'
  method: MoveMethod
  amount: string
  warehouseId?: string
  comment?: string
}

export const createTransfer = (input: TransferInput, idempotencyKey: string) =>
  send<Transfer>('POST', '/api/payments/transfers', input, idempotencyKey)

export const recordOwnerMoney = (input: OwnerMoneyInput, idempotencyKey: string) =>
  send<OwnerMoney>('POST', '/api/payments/owner-money', input, idempotencyKey)

/** Adds the opposite row and answers it. */
export const reverseTransfer = (id: string, input: { date: string; reason: string }, idempotencyKey: string) =>
  send<Transfer>('POST', `/api/payments/transfers/${encodeURIComponent(id)}/reverse`, input, idempotencyKey)

export const reverseOwnerMoney = (id: string, input: { date: string; reason: string }, idempotencyKey: string) =>
  send<OwnerMoney>('POST', `/api/payments/owner-money/${encodeURIComponent(id)}/reverse`, input, idempotencyKey)
