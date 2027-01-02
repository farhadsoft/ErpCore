import { addDecimals } from '../journal/decimal'
import { normalizeDecimal } from '../metadata/fields'
import type { Series, SeriesQuantity, TotalQuantity } from './api'

/** A product kept by series: its series, and what of them is on hand where the member may read it. */
export type ProductSeries = {
  list: readonly Series[]
  /** Null without the right to read stock. */
  stock: readonly SeriesQuantity[] | null
  /** Asked for only where stock without a series is shown; null when it cannot be told (see `unnamed`). */
  total: readonly TotalQuantity[] | null
  /** Whether the company keeps goods states of its own: a total then holds more than the series count, which is New only. */
  states?: boolean
}

/**
 * What a line holds: a series of the list (`id`), a name typed for one that is not there yet, or, on a count, the choice of the
 * stock that has no series (`none`).
 */
export type SeriesValue = { id: string; name: string; none?: boolean }

export const NO_SERIES: SeriesValue = { id: '', name: '' }

/** How a line takes a series: goods coming in may name a new one, a count may too, goods going out only choose. */
export type SeriesMode = 'receive' | 'count' | 'pick'

/** The server's rule for "the same name": trimmed, whatever the case, İ and ı counting as I. */
export const seriesKey = (name: string) =>
  // One letter for one, as the server writes capitals: ß stays ß, not SS.
  Array.from(name.trim().normalize('NFC').replaceAll('İ', 'I').replaceAll('ı', 'I'), (letter) => {
    const capital = letter.toUpperCase()
    return capital.length === letter.length ? capital : letter
  }).join('')

/** What the list is searched by: the same, with spaces and dashes left out, as a name is seldom typed with them. */
export const searchKey = (name: string) => seriesKey(name).replace(/[\s\p{Pd}\u2212]/gu, '')

export const isZero = (value: string) => !/[1-9]/.test(value)

export const isAbove = (value: string) => !value.startsWith('-') && !isZero(value)

const negated = (value: string) => (value.startsWith('-') ? value.slice(1) : `-${value}`)

/** `a - b` of two wire decimals. */
export const difference = (a: string, b: string) => addDecimals([a, negated(b)]) ?? '0'

/** What another line of the document takes of a series: its number as on screen and its quantity, as typed. */
export type Taken = { seriesId: string; line: number; quantity: string }

/** The other lines of line `at`'s product that name a series. */
export function takenElsewhere(
  lines: readonly { productId: string; seriesId: string | undefined; quantity: string }[],
  at: number,
): Taken[] {
  const product = lines[at]?.productId
  return lines.flatMap((line, index) =>
    index !== at && line.productId === product && line.seriesId
      ? [{ seriesId: line.seriesId, line: index + 1, quantity: line.quantity }]
      : [],
  )
}

/** A typed quantity as a decimal string, `'0'` while it is none. */
const typedAmount = (quantity: string) => addDecimals([normalizeDecimal(quantity.trim()).replace(/\.$/, '')]) ?? '0'

/**
 * Whether a series that holds `held` has less than a line asks for, once the other lines have taken theirs. A line that asks
 * for nothing yet is short of nothing.
 */
export function holdsTooLittle(held: string, seriesId: string, needed: string, taken: readonly Taken[]): boolean {
  const asked = typedAmount(needed)
  const others = taken.filter((one) => one.seriesId === seriesId).map((one) => negated(typedAmount(one.quantity)))
  return isAbove(asked) && isAbove(difference(asked, addDecimals([held, ...others]) ?? held))
}

/** What one series has in one warehouse, `'0'` for nothing; null when stock cannot be read or no warehouse is chosen. */
export function quantityOf(series: ProductSeries, seriesId: string, warehouseId: string): string | null {
  if (!series.stock || !warehouseId) return null
  const line = series.stock.find((held) => held.characteristicId === seriesId && held.warehouseId === warehouseId)
  return line?.quantity ?? '0'
}

/** The New goods of a total's line that are of no series; a line with no parts is all of that kind. */
const newWithoutSeries = (line: TotalQuantity) =>
  line.parts?.length
    ? (line.parts.find((part) => part.characteristicId == null && part.stateId == null)?.quantity ?? '0')
    : line.quantity

/**
 * The stock that has no series yet, in the warehouses `counts` keeps: the product's total less what its series hold, or, with
 * goods states, what the split of each line says. The total lists every warehouse of the company while the series and the
 * splits are the member's own, so the caller says which are the member's.
 */
export function unnamed(series: ProductSeries, counts: (warehouseId: string) => boolean): string | null {
  if (!series.total) return null
  const totals = series.total.filter((line) => counts(line.warehouseId))
  if (series.states) return addDecimals(['0', ...totals.map(newWithoutSeries)])
  if (!series.stock) return null
  return addDecimals([
    '0',
    ...totals.map((line) => line.quantity),
    ...series.stock.filter((line) => counts(line.warehouseId)).map((line) => negated(line.quantity)),
  ])
}

/** The series a line may be offered: by mode, and for goods going out only what the warehouse has. */
export function offered(series: ProductSeries, mode: SeriesMode, warehouseId: string): readonly Series[] {
  const held = (one: Series) => quantityOf(series, one.id, warehouseId)
  if (mode === 'receive') return series.list.filter((one) => one.isActive)
  if (mode === 'count') return series.list.filter((one) => one.isActive || /[1-9]/.test(held(one) ?? '0'))
  // A switched-off series that still holds stock can be sold and moved out.
  return series.list.filter((one) => {
    const quantity = held(one)
    return quantity === null ? one.isActive : isAbove(quantity)
  })
}

export const named = (list: readonly Series[], name: string) => {
  const key = seriesKey(name)
  return key === '' ? undefined : list.find((one) => seriesKey(one.value) === key)
}

/** The typed text as the line's value: a series of that name is taken at once. */
export function typedSeries(series: ProductSeries, mode: SeriesMode, warehouseId: string, name: string): SeriesValue {
  const among = mode === 'pick' ? offered(series, mode, warehouseId) : series.list
  return { id: named(among, name)?.id ?? '', name }
}

/** What stops a line of a product kept by series from being posted. */
export function seriesFault(series: ProductSeries, value: SeriesValue, mode: SeriesMode): 'missing' | 'switchedOff' | null {
  if (!value.id && (mode === 'pick' || !value.name.trim())) return 'missing'
  if (mode === 'receive' && named(series.list, value.name)?.isActive === false) return 'switchedOff'
  return null
}

/** Which of a product's stock a line speaks of; null while it names none. A line with no series names that stock. */
export function seriesIdentity(value: SeriesValue): string | null {
  if (value.id) return value.id
  if (value.name.trim()) return seriesKey(value.name)
  return value.none ? '' : null
}

/**
 * What stops a count line of a product kept by series. Stock without a series is counted only while there is some, and only
 * down; `unnamedStock` is null where it cannot be told, and the server decides then.
 */
export function countFault(value: SeriesValue, unnamedStock: string | null, counted: string): 'missing' | 'countDownOnly' | null {
  if (value.id || value.name.trim()) return null
  if (!value.none || (unnamedStock !== null && isZero(unnamedStock))) return 'missing'
  if (unnamedStock !== null && isAbove(counted) && isAbove(difference(counted, unnamedStock))) return 'countDownOnly'
  return null
}

/**
 * The series of a line as the server takes it. `series` is `null` for a product known not to be kept by series, and undefined
 * while that is not known yet: a chosen series is then sent as it is, so that a saved draft does not lose it.
 */
export function seriesBody(
  series: ProductSeries | null | undefined,
  value: SeriesValue | undefined,
): { characteristicId?: string; characteristic?: string } {
  if (series === null || !value) return {}
  if (value.id) return { characteristicId: value.id }
  const name = value.name.trim()
  return name ? { characteristic: name } : {}
}
