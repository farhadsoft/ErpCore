import type { IntlShape } from 'react-intl'
import type { ProblemError } from '../metadata/api'
import { message } from './locale'

const HOLDER_CODES = ['catalog.code_taken', 'inventory.warehouse_code_taken', 'parties.tax_id_taken'] as const

/** Who already has the code or the tax ID, and what to do; null when the refusal is another one or names nobody (decision 174). */
export function holderText(intl: IntlShape, { code, holder }: ProblemError): string | null {
  const known = HOLDER_CODES.find((one) => one === code)
  return known && holder ? intl.formatMessage(message(`refusalFacts.${known}`), holder) : null
}
