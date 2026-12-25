import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { ActionKeys } from '../sales/actionKeys'
import { reverseEntry } from '../sales/payments'
import type { Payment } from './api'
import { PAYMENT_METHODS } from './paymentText'
import { ReverseForm } from './ReverseForm'

type Props = {
  payment: Payment
  /** The invoice the money belongs to. */
  invoiceNumber: string
  /** The journal's keys, see `ReverseForm`. */
  keys: ActionKeys
  onReversed: (undo: Payment) => void
  onClose: (stale: boolean) => void
}

/** Takes back a payment or a refund recorded by mistake. */
export function ReverseDialog({ payment, invoiceNumber, keys, onReversed, onClose }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const refund = payment.kind === 'refund'
  const label = (key: MessageKey) => intl.formatMessage(message(key))

  return (
    <ReverseForm
      title={refund ? 'journal.reverse.titleRefund' : 'journal.reverse.titlePayment'}
      record={{ id: payment.id, date: payment.paymentDate }}
      hint={refund ? 'journal.reverse.hintRefund' : 'journal.reverse.hintPayment'}
      personalHint="journal.reverse.hintPersonal"
      earlierYear={refund ? undefined : 'journal.reverse.earlierYear'}
      send={(input, key) => reverseEntry(payment, input, key)}
      keys={keys}
      onReversed={onReversed}
      onClose={onClose}
    >
      <dl className="dialog-summary">
        <div>
          <dt>{label('confirm.detail.document')}</dt>
          <dd>{invoiceNumber}</dd>
        </div>
        <div>
          <dt>{label('payment.date')}</dt>
          <dd>{formatDate(payment.paymentDate, format)}</dd>
        </div>
        <div>
          <dt>{label('payment.method')}</dt>
          <dd>{label(PAYMENT_METHODS[payment.method])}</dd>
        </div>
        <div className="dialog-summary-total">
          <dt>{label(refund ? 'journal.reverse.amountReturned' : 'payment.amount')}</dt>
          <dd>
            {/* A refund's row carries a minus; the question is about the money that was given. */}
            <MoneyText amount={payment.amount.replace(/^-/, '')} currency={payment.currency} />
          </dd>
        </div>
      </dl>
    </ReverseForm>
  )
}
