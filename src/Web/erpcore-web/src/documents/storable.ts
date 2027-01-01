import { normalizeDecimal } from '../metadata/fields'

/**
 * Why the books cannot keep a quantity or a price as typed, as the server judges it: more than 14 digits before the point, or
 * more than 4 after it (a price that fine is rounded, not refused). Null when they can, or when it is not a number.
 */
export function unstorable(typed: string): 'large' | 'fine' | null {
  const number = /^(\d*)(?:\.(\d*))?$/.exec(normalizeDecimal(typed.trim()))
  if (!number) return null
  const [, whole, fraction = ''] = number
  if (whole.replace(/^0+/, '').length > 14) return 'large'
  return fraction.replace(/0+$/, '').length > 4 ? 'fine' : null
}
