import { normalizeDecimal } from '../metadata/fields'
import { isPositive, minus, type ReceiptLineInput } from './transit'

/** What the receiving side types for one sent line, and what stands in the way of sending it. */

export type Reason = 'short' | 'damaged' | 'wrong_goods' | 'extra'

export type Entry = {
  arrived: string
  /** The problem part is open: asked for, or the number differs from what was sent. */
  open: boolean
  reason: '' | Reason
  damaged: string
  choice: '' | 'in' | 'back'
  note: string
}

export type Fault = 'quantity' | 'reason' | 'damaged' | 'choice' | 'tooMany'

const QUANTITY = /^\d+(\.\d{1,4})?$/

/** A typed quantity as the wire takes it; `null` while it is not a number with at most four decimals. */
export const read = (value: string): string | null => {
  const text = normalizeDecimal(value.trim())
  return QUANTITY.test(text) ? text : null
}

const least = (a: string, b: string) => (isPositive(minus(a, b)) ? b : a)

/** How one line reads against what is expected: figures are null while the number typed will not do. */
export function weigh(entry: Entry, expected: string) {
  const arrived = read(entry.arrived)
  if (arrived === null) return { arrived, short: '0', extra: '0', damaged: null as string | null }
  const short = isPositive(minus(expected, arrived)) ? minus(expected, arrived) : '0'
  const extra = isPositive(minus(arrived, expected)) ? minus(arrived, expected) : '0'
  const taken = least(arrived, expected)
  const typed = entry.reason === 'damaged' ? read(entry.damaged) : null
  const damaged = typed !== null && isPositive(typed) && !isPositive(minus(typed, taken)) ? typed : null
  return { arrived, short, extra, damaged }
}

/** What stops this line from being sent. Above what was sent, only "extra" goes on: the surplus is noted, not received. */
export function faultsOf(entry: Entry, expected: string): Fault[] {
  const { arrived, short, extra, damaged } = weigh(entry, expected)
  if (arrived === null) return ['quantity']
  const found: Fault[] = []
  if (isPositive(extra) && entry.reason !== 'extra') found.push('tooMany')
  if (isPositive(short) && (entry.reason === '' || entry.reason === 'extra')) found.push('reason')
  if (entry.reason === 'damaged') {
    if (damaged === null) found.push('damaged')
    else if (entry.choice === '') found.push('choice')
  }
  return found
}

/** The line as the server takes it; call only for a line with no fault. */
export function toInput(lineNo: number, entry: Entry, expected: string): ReceiptLineInput {
  const { arrived, short, extra, damaged } = weigh(entry, expected)
  const taken = least(arrived ?? '0', expected)
  const note = entry.note.trim()
  return {
    lineNo,
    good: damaged === null ? taken : minus(taken, damaged),
    ...(damaged !== null && (entry.choice === 'back' ? { damagedBack: damaged } : { damagedIn: damaged })),
    ...(isPositive(extra) && { extra }),
    // What is missing beside a damaged item is short, which the server takes when no reason is named.
    ...(isPositive(short) && (entry.reason === 'short' || entry.reason === 'wrong_goods') && { reason: entry.reason }),
    ...(note && entry.open && { note }),
  }
}
