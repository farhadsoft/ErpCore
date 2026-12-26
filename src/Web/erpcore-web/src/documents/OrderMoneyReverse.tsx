import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { ReverseForm } from '../journal/ReverseForm'
import type { ActionKeys } from '../sales/actionKeys'
import { reverseAdvance, type AdvanceRow } from '../sales/advances'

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
