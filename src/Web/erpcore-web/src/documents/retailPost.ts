import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney } from '../i18n/format'
import { message } from '../i18n/locale'
import { inSentence } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import type { InvoiceDetail } from '../sales/api'
import type { PostPayment } from '../sales/retail'
import type { PayRefusal } from './RetailPayDialog'
import { useFailureText } from './useFailureText'
import { useLostAnswer } from './useLostAnswer'
import { above } from './useOrderMoney'

/** What the payment window says about a stored invoice. */
export type PayFigures = { total: string; currency: string; advance?: string; toPay: string | null }

/**
 * The figures of a stored invoice, or null when nothing is left to pay. What an order's money already paid is the server's to
 * say: without `payments.read` it is left out, and then the server alone knows what is to pay.
 */
export function payFigures(detail: InvoiceDetail): PayFigures | null {
  const total = detail.gross
  const toPay = detail.orderId ? (detail.toPay ?? null) : total
  if (!above(total) || (toPay !== null && !above(toPay))) return null
  return { total, currency: detail.currency, advance: detail.advanceToApply, toPay }
}

/**
 * What stays owed after the post, or null when that cannot be said: an order's advance is left out without `payments.read`.
 */
export const leftOwed = (figures: PayFigures, readsPayments: boolean): string | null =>
  figures.toPay ?? (readsPayments ? figures.total : null)

/** The part of a post's action key that the money adds: another method, amount or date is another request. */
export const paymentKey = (payment?: PostPayment): string =>
  payment ? `:${payment.method}:${payment.amount}:${payment.date}` : ''

/**
 * Which refusals of a post with money the payment window keeps, because they are answered there: the amount, the date, what
 * Payments refuses, and an answer that never came. Null for every other one: the screen behind says it.
 */
export function usePayRefusal(): (cause: unknown, currency: string) => PayRefusal | null {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useFailureText()
  const lost = useLostAnswer()
  return (cause, currency) => {
    const unknown = lost(cause, 'lost.checkList')
    if (unknown) return { said: unknown }
    if (!(cause instanceof ProblemError) || cause.code === undefined) return null
    const notPosted = (text: string) => intl.formatMessage(message('form.postError'), { reason: text })
    if (cause.code === 'sales.retail_payment_must_equal_total' && cause.toPay !== undefined) {
      const amount = formatMoney(cause.toPay, currency, format)
      return { said: { text: notPosted(intl.formatMessage(message('retail.pay.changed'), { amount })) }, toPay: cause.toPay }
    }
    const aboutMoney =
      cause.code === 'sales.retail_payment_must_equal_total' ||
      cause.code === 'sales.retail_payment_date_invalid' ||
      cause.code === 'identity.period_closed' ||
      cause.code.startsWith('payments.') ||
      Object.keys(cause.errors).some((pointer) => pointer.startsWith('/payment'))
    return aboutMoney ? { said: inSentence(reason(cause), notPosted) } : null
  }
}
