import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney } from '../i18n/format'
import { message } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { addDecimals } from '../journal/decimal'
import type { Payment } from '../journal/api'
import type { ActionKeys } from '../sales/actionKeys'
import { createPayment, type PaymentInput } from '../sales/payments'
import type { PostPayment } from '../sales/retail'
import type { PayRefusal } from './RetailPayDialog'
import { useFailureText } from './useFailureText'
import { useLostAnswer } from './useLostAnswer'

/** A customer named in the payment window, and the total the window showed when the post was asked (ERPCO-965). */
export type Named = { id: string; name: string; total: string }

/** A sale that was posted while its money was not recorded. What was sent fills the payment window; `lost` when no answer came. */
export type Unrecorded = { said: Said; sent: PaymentInput; lost: boolean }

/**
 * The saved sale's total is not the one the window showed: nothing is posted, and the window shows the new one.
 */
export function useTotalChanged(): (saved: string | undefined, named: Named, currency: string) => PayRefusal | null {
  const intl = useIntl()
  const format = useDisplayFormat()
  return (saved, named, currency) => {
    const apart = saved === undefined ? null : addDecimals([saved, `-${named.total}`])
    if (saved === undefined || apart === null || /^-?0*(\.0*)?$/.test(apart)) return null
    const amount = formatMoney(saved, currency, format)
    return { said: { text: intl.formatMessage(message('retail.pay.totalChanged'), { amount }) }, total: saved }
  }
}

/**
 * The server takes money with a post only from the shop's own buyer, so what a named customer pays at the counter is recorded
 * right after the sale is posted (ERPCO-965).
 */
export function useRecordNamed() {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useFailureText()
  const lost = useLostAnswer()
  return async (
    keys: ActionKeys,
    invoiceId: string,
    money: PostPayment,
    employeeId: string | undefined,
    currency: string,
  ): Promise<{ payment: Payment; unrecorded?: never } | { unrecorded: Unrecorded; payment?: never }> => {
    const input: PaymentInput = {
      invoiceId,
      paymentDate: money.date,
      method: money.method,
      amount: money.amount,
      ...(employeeId ? { employeeId } : {}),
    }
    try {
      return { payment: await keys.run(`pay:${JSON.stringify(input)}`, (key) => createPayment(input, key)) }
    } catch (cause) {
      // Nobody knows whether it arrived: saving in the payment window sends the very same request, which is recorded once.
      const unknown = lost(cause, 'lost.checkList')
      if (unknown) return { unrecorded: { said: unknown, sent: input, lost: true } }
      const amount = formatMoney(money.amount, currency, format)
      const said = inSentence(reason(cause), (text) => intl.formatMessage(message('retail.pay.unrecorded'), { amount, reason: text }))
      return { unrecorded: { said, sent: input, lost: false } }
    }
  }
}
