import type { IntlShape } from 'react-intl'
import { message } from './locale'

/**
 * A failure that is no refusal of the server, in words. `fetch` rejects with a `TypeError` when no answer came, and the
 * browser's text for it ("Failed to fetch") is English in every language.
 */
export function plainReason(intl: IntlShape, cause: unknown): string {
  if (cause instanceof TypeError) return intl.formatMessage(message('problem.noAnswer'))
  return cause instanceof Error ? cause.message : String(cause)
}
