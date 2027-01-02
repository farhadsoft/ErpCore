import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { ActionKeys } from '../sales/actionKeys'
import { reverseEntry } from '../sales/payments'
import type { Payment } from './api'
import { PAYMENT_METHODS, isGivenBack } from './paymentText'
import { ReverseForm } from './ReverseForm'

type Props = {
  payment: Payment
  /** The invoice, the order, the old debt or the old advance the money belongs to. */
  document: string
  /** The money paid a sale to a shop's retail buyer, so taking it back leaves that invoice unpaid. */
  retailSale?: boolean
  /** The journal's keys, see `ReverseForm`. */
  keys: ActionKeys
  onReversed: (undo: { id: string }) => void
  onClose: (stale: boolean) => void
}

/** Takes back a payment or a refund recorded by mistake. */
export function ReverseDialog({ payment, document, retailSale, keys, onReversed, onClose }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const refund = isGivenBack(payment)
  // The server dates the undo of money paid ahead itself, on an order and on an old advance.
  const ahead = Boolean(payment.orderId || payment.openingAdvanceId)
  const label = (key: MessageKey) => intl.formatMessage(message(key))

  return (
    <ReverseForm
      title={refund ? 'journal.reverse.titleRefund' : 'journal.reverse.titlePayment'}
      record={{ id: payment.id, date: payment.paymentDate }}
      fixedDate={ahead}
      action={refund ? 'journal.action.cancelRecord' : 'journal.action.reverse'}
      // Money on an old debt has no invoice, so there is nothing to give back through.
      hint={refund || payment.openingDebtId ? 'journal.reverse.hintRefund' : ahead ? 'order.money.reverseHint' : 'journal.reverse.hintPayment'}
      personalHint="journal.reverse.hintPersonal"
      earlierYear={refund || ahead ? undefined : 'journal.reverse.earlierYear'}
      send={(input, key) => reverseEntry(payment, input, key)}
      keys={keys}
      onReversed={onReversed}
      onClose={onClose}
    >
      <dl className="dialog-summary">
        <div>
          <dt>{label('confirm.detail.document')}</dt>
          <dd>{document}</dd>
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
      {retailSale && (
        <p role="note" className="state-banner">
          {label('retail.undo.warning')}
        </p>
      )}
    </ReverseForm>
  )
}
