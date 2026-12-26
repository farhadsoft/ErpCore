import { apiFetch } from '../auth/apiFetch'
import { getJson, withQuery } from '../journal/api'
import { readProblem } from '../metadata/api'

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

/** A shop's till by its id, `null` for the cash of no shop, `undefined` for all of them together. */
export const readTillDay = (warehouseId: string | null | undefined, signal: AbortSignal) =>
  getJson<TillDay>(withQuery('/api/payments/tills/today', warehouseId === null ? { noShop: 'true' } : { warehouseId }), signal)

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
