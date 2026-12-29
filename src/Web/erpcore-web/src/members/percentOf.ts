import { trimZeros } from '../i18n/format'
import { normalizeDecimal } from '../metadata/fields'

const PERCENT = /^\d{1,3}([.,]\d{1,2})?$/

/** A typed percent as sent: the point, no idle zeros, empty as 0; null when it is not 0 to 100 with at most two decimals. */
export function percentOf(typed: string): string | null {
  const value = typed.trim() || '0'
  if (!PERCENT.test(value)) return null
  const wire = trimZeros(normalizeDecimal(value))
  return Number(wire) <= 100 ? wire : null
}
