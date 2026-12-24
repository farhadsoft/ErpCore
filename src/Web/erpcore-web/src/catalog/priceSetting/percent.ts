import { normalizeDecimal } from '../../metadata/fields'

/*
 * The arithmetic of a price setting document: a price is a decimal string with at most 4 decimals, and a change by % is rounded to
 * a step. Every digit goes through BigInt: no price ever passes through a float.
 */

export const STEPS = ['0.01', '0.05', '0.10', '1'] as const
export type Step = (typeof STEPS)[number]

export const METHODS = ['arithmetic', 'up', 'down'] as const
export type Method = (typeof METHODS)[number]

/** 14 integer digits and 4 decimals: what the server's `numeric(18,4)` holds. */
const PRICE = /^(\d{1,14})(?:\.(\d{1,4}))?$/
const PERCENT = /^([+\-−]?)(\d{1,6})(?:\.(\d{1,4}))?$/
/** The largest price, in units of 10^-4. */
const MAX_PRICE = 999999999999999999n

/** A step in units of 10^-10, the scale of `price × (100 + percent) / 100`. */
const STEP_UNITS: Record<Step, bigint> = {
  '0.01': 100_000_000n,
  '0.05': 500_000_000n,
  '0.10': 1_000_000_000n,
  '1': 10_000_000_000n,
}

/** A price as typed (comma or point), in units of 10^-4; `null` when it is not a price the server would take. */
export function priceUnits(typed: string): bigint | null {
  const match = PRICE.exec(normalizeDecimal(typed.trim()))
  return match ? BigInt(match[1] + (match[2] ?? '').padEnd(4, '0')) : null
}

/** A change in %, in units of 10^-4 of a percent; `null` when it is not a number. */
export function percentUnits(typed: string): bigint | null {
  const match = PERCENT.exec(normalizeDecimal(typed.trim()))
  if (!match) return null
  const units = BigInt(match[2] + (match[3] ?? '').padEnd(4, '0'))
  return match[1] === '-' || match[1] === '−' ? -units : units
}

export type Changed =
  | { kind: 'price'; value: string }
  /** The result is below zero; `value` is what it would be, for the sample. */
  | { kind: 'negative'; value: string }
  | { kind: 'tooLarge' }

/**
 * `price` changed by `percent` %, rounded to `step`: "arithmetic" rounds a half away from zero, "up" and "down" go to the next and
 * the previous step. `null` when the price or the percent is not a number.
 */
export function changeByPercent(price: string, percent: string, step: Step, method: Method): Changed | null {
  const base = priceUnits(price)
  const change = percentUnits(percent)
  if (base === null || change === null) return null

  // Units of 10^-10: 10^-4 of the price times 10^-6 of the factor (1 + percent / 100).
  const exact = base * (1_000_000n + change)
  const size = exact < 0n ? -exact : exact
  const unit = STEP_UNITS[step]
  let steps = size / unit
  const rest = size % unit
  if ((method === 'arithmetic' && rest * 2n >= unit) || (method === 'up' && rest > 0n)) steps += 1n

  // Every step is a whole number of hundredths.
  const hundredths = (steps * unit) / 100_000_000n
  const digits = hundredths.toString().padStart(3, '0')
  const value = `${digits.slice(0, -2)}.${digits.slice(-2)}`
  if (exact < 0n) return { kind: 'negative', value: `-${value}` }
  return hundredths * 100n > MAX_PRICE ? { kind: 'tooLarge' } : { kind: 'price', value }
}
