import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { ReverseForm } from '../journal/ReverseForm'
import type { ActionKeys } from '../sales/actionKeys'
import { reverseAdvance, takeBackAdvance, type AdvanceApplication, type AdvanceRow } from '../sales/advances'

type Props = {
  /** The order's title, as its form shows it. */
  order: string
  row: AdvanceRow
  keys: ActionKeys
  onReversed: () => void
  onClose: (stale: boolean) => void
}

/** "Reverse payment" for a row of an order's money: the reason only, the server dates it today. */
export function OrderMoneyReverse({ order, row, keys, onReversed, onClose }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const returned = row.kind === 'refund'

  return (
    <ReverseForm
      title={returned ? 'journal.reverse.titleRefund' : 'journal.reverse.titlePayment'}
      record={row}
      fixedDate
      action={returned ? 'journal.action.cancelRecord' : 'journal.action.reverse'}
      hint={returned ? 'journal.reverse.hintRefund' : 'order.money.reverseHint'}
      personalHint="journal.reverse.hintPersonal"
      send={({ reason }, key) => reverseAdvance(row.id, { reason }, key)}
      keys={keys}
      onReversed={onReversed}
      onClose={onClose}
    >
      <dl className="dialog-summary">
        <div>
          <dt>{label('confirm.detail.document')}</dt>
          <dd>{order}</dd>
        </div>
        <div>
          <dt>{label('payment.date')}</dt>
          <dd>{formatDate(row.date, format)}</dd>
        </div>
        <div>
          <dt>{label('payment.method')}</dt>
          <dd>{label(`journal.method.${row.method}`)}</dd>
        </div>
        <div className="dialog-summary-total">
          <dt>{label('payment.amount')}</dt>
          <dd>
            <MoneyText amount={row.amount} currency={row.currency} />
          </dd>
        </div>
      </dl>
    </ReverseForm>
  )
}

type TakeBackProps = {
  use: Pick<AdvanceApplication, 'id' | 'date' | 'amount'>
  currency: string
  /** Null for an invoice whose number the member may not see. */
  invoiceNumber: string | null
  keys: ActionKeys
  /** Where the money goes back to; the order, unless said otherwise. */
  hint?: MessageKey
  onTakenBack: () => void
  onClose: (stale: boolean) => void
}

/** "Take money back from the invoice": the reason only. The money is then held on the order, or on the old advance, again. */
export function OrderMoneyTakeBack({
  use,
  currency,
  invoiceNumber,
  keys,
  hint = 'order.money.takeBack.note',
  onTakenBack,
  onClose,
}: TakeBackProps) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const label = (key: MessageKey) => intl.formatMessage(message(key))

  return (
    <ReverseForm
      title="order.money.takeBack.title"
      action="order.money.takeBack"
      record={use}
      undated={{}}
      hint={hint}
      ledgerNote={false}
      personalHint="journal.reverse.hintPersonal"
      send={({ reason }, key) => takeBackAdvance(use.id, { reason }, key)}
      keys={keys}
      onReversed={onTakenBack}
      onClose={onClose}
    >
      <dl className="dialog-summary">
        <div>
          <dt>{label('confirm.detail.document')}</dt>
          <dd>{intl.formatMessage(message('form.title.invoice'), { number: invoiceNumber ?? label('sales.missing') })}</dd>
        </div>
        <div>
          <dt>{label('payment.date')}</dt>
          <dd>{formatDate(use.date, format)}</dd>
        </div>
        <div className="dialog-summary-total">
          <dt>{label('payment.amount')}</dt>
          <dd>
            <MoneyText amount={use.amount} currency={currency} />
          </dd>
        </div>
      </dl>
    </ReverseForm>
  )
}
