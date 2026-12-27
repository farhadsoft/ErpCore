/*
 * How one product's stock in one warehouse splits by series and state (ERPCO-679). The server sends the parts only where some
 * of the stock is of a series or in a state other than New, ordered "no series" first, then series by name, New before others.
 */
import { addDecimals } from '../journal/decimal'
import { isZero } from './series'

export type StockPart = {
  characteristicId?: string | null
  characteristic?: string | null
  /** Null or absent for New, the built-in state. */
  stateId?: string | null
  state: string
  canBeSold: boolean
  quantity: string
}

/** The two fields a split adds to a stock row. */
export type Split = { parts?: readonly StockPart[] | null; sellableQuantity?: string | null }

export type StateQuantity = { stateId: string | null; state: string; quantity: string }

export type SeriesLine = { id: string | null; name: string | null; quantity: string; states: StateQuantity[] }

const sum = (parts: readonly StockPart[]) => addDecimals(parts.map((part) => part.quantity)) ?? '0'

function groupBy<K>(parts: readonly StockPart[], key: (part: StockPart) => K) {
  const groups = new Map<K, StockPart[]>()
  for (const part of parts) {
    const held = groups.get(key(part))
    if (held) held.push(part)
    else groups.set(key(part), [part])
  }
  return groups
}

/** What each state holds, New first; empty while all of it is New. */
export function byState(parts: readonly StockPart[] | null | undefined): StateQuantity[] {
  if (!parts?.some((part) => part.stateId != null)) return []
  return [...groupBy(parts, (part) => part.stateId ?? null)]
    .map(([stateId, held]) => ({ stateId, state: held[0].state, quantity: sum(held) }))
    .sort((a, b) => Number(a.stateId !== null) - Number(b.stateId !== null))
}

/** One line a series, in the server's order; empty while none of it is of a series. */
export function bySeries(parts: readonly StockPart[] | null | undefined): SeriesLine[] {
  if (!parts?.some((part) => part.characteristicId != null)) return []
  return [...groupBy(parts, (part) => part.characteristicId ?? null)].map(([id, held]) => ({
    id,
    name: id === null ? null : (held[0].characteristic ?? ''),
    quantity: sum(held),
    states: byState(held),
  }))
}

/** There is stock, and none of it may be sold. */
export const nothingToSell = (quantity: string | null, sellable: string | null | undefined) =>
  quantity != null && !isZero(quantity) && sellable != null && isZero(sellable)
