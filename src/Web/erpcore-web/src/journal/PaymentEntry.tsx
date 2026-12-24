import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'
import type { Payment } from './api'
import { paymentEntry } from './paymentText'

/** What a row of money is: taken, given back, or the undo of one of the two with its reason. An undone row says so. */
export function PaymentEntry({ payment }: { payment: Pick<Payment, 'kind' | 'reversesId' | 'reversedById' | 'reason'> }) {
  const intl = useIntl()
  if (payment.reversesId)
    return (
      <>
        {intl.formatMessage(message('journal.entry.reversal'))}
        {payment.reason && <span className="muted entry-reason">{payment.reason}</span>}
      </>
    )
  return (
    <>
      {intl.formatMessage(message(paymentEntry(payment)))}
      {payment.reversedById && <span className="tag">{intl.formatMessage(message('journal.entry.reversed'))}</span>}
    </>
  )
}
