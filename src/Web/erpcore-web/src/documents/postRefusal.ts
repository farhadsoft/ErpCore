import type { IntlShape } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import { isBlankLine, unitOfLine, type Draft } from './draft'
import { lineSaid } from './lineSaid'
import { refusedAt, refusedLine, type Refused } from './refusedAt'

/**
 * The next step for a short stock. A member who may not write stock cannot receive the goods, and must not be sent to another
 * warehouse for goods that are in this one (GH #1139).
 */
export const shortStockAdvice = (mayReceive: boolean): MessageKey =>
  mayReceive ? 'form.availability.next' : 'form.availability.next.noReceipt'

/** The row a shortage is about, when the refusal points at none and only one row holds those goods. */
function shortRow(cause: unknown, sent: Draft): Refused | null {
  const shortage = cause instanceof ProblemError ? cause.shortage : undefined
  if (!shortage?.productId) return null
  const rows = sent.lines.filter(
    (row) =>
      !isBlankLine(row) &&
      row.productId === shortage.productId &&
      (!shortage.characteristicId || row.series?.id === shortage.characteristicId),
  )
  return rows.length === 1 ? { field: 'quantity', key: rows[0].key, line: sent.lines.indexOf(rows[0]) + 1 } : null
}

/**
 * Why a sales document was not posted, as its form and its list both say it (GH #814): the sentence, with the line the refusal
 * points at and a shortage in that line's unit; the next step for a short stock; and apart from them what support needs.
 * `sent` is the document the server holds and `reason` words the failure itself. `refused` is where to mark the form.
 */
export function postRefusal(
  intl: IntlShape,
  reason: (cause: unknown, unit?: string | null) => Said,
  cause: unknown,
  sent: Draft,
  mayReceive: boolean,
): { said: Said; refused: Refused | null } {
  const refused = refusedAt(cause, sent) ?? shortRow(cause, sent)
  const line = refusedLine(refused)
  // A shortage counts in the unit of the line that is short.
  const lacked = cause instanceof ProblemError ? cause.shortage?.productId : undefined
  const short = sent.lines.find((row) => row.productId === lacked)
  const worded = lineSaid(intl, reason(cause, short && unitOfLine(short)), cause, refused, sent)
  const failed = inSentence(worded, (said) =>
    intl.formatMessage(message(line === undefined ? 'form.postError' : 'form.postError.line'), { reason: said, line }),
  )
  const lacking = cause instanceof ProblemError && cause.code === 'inventory.insufficient_stock'
  // Another series of the same goods may have enough, so the advice for a short series is another line, not a receipt.
  const advice = cause instanceof ProblemError && cause.shortage?.characteristicId ? 'series.shortAdvice' : shortStockAdvice(mayReceive)
  return { said: lacking ? { ...failed, next: intl.formatMessage(message(advice)) } : failed, refused }
}
