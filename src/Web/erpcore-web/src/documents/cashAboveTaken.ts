import type { IntlShape } from 'react-intl'
import { formatMoney, type DisplayFormat } from '../i18n/format'
import { message } from '../i18n/locale'
import type { ProblemError } from '../metadata/api'
import { isNotPositive } from './money'

/**
 * More cash than may go back (decision 159), said with the document, the most and what was typed (decision 174).
 * The most comes from the server alone, which sends it only to who may read payments.
 */
export function cashAboveTaken(
  intl: IntlShape,
  format: DisplayFormat,
  problem: ProblemError,
  number: string,
  typed: string,
  currency: string,
): string {
  const told = problem.price?.code === 'payments.cash_above_taken' ? problem.price : null
  const key = !told
    ? 'moneyRefusal.cashAboveTakenPlain'
    : isNotPositive(told.most) ? 'moneyRefusal.cashNoneTaken' : 'moneyRefusal.cashAboveTaken'
  return intl.formatMessage(message(key), {
    number,
    typed: formatMoney(typed, currency, format),
    ...(told && { most: formatMoney(told.most, told.currency, format) }),
  })
}
