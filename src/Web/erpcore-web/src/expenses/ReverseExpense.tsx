import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { ReverseForm } from '../journal/ReverseForm'
import type { ActionKeys } from '../sales/actionKeys'
import { reverseExpense, type Expense } from './api'
import { articleName, PAID_FROM } from './expenseText'

type Props = {
  expense: Expense
  keys: ActionKeys
  onReversed: (undo: Expense) => void
  onClose: (stale: boolean) => void
}

/** Takes one expense back, from the expense list or from the till it was paid from. */
export function ReverseExpense({ expense, keys, onReversed, onClose }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  return (
    <ReverseForm
      title="expense.reverse.title"
      record={expense}
      hint="expense.reverse.hint"
      ledgerNote={false}
      action="journal.action.cancelRecord"
      personalHint="journal.reverse.hintPersonal"
      send={(input, key) => reverseExpense(expense.id, input, key)}
      keys={keys}
      onReversed={onReversed}
      onClose={onClose}
    >
      <dl className="dialog-summary">
        <div>
          <dt>{label('expense.column.number')}</dt>
          <dd>{expense.number}</dd>
        </div>
        <div>
          <dt>{label('expense.column.category')}</dt>
          <dd>{articleName(intl, expense.category, expense.categoryName)}</dd>
        </div>
        <div>
          <dt>{label('payment.date')}</dt>
          <dd>{formatDate(expense.date, format)}</dd>
        </div>
        <div>
          <dt>{label('expense.from')}</dt>
          <dd>{[label(PAID_FROM[expense.method]), expense.warehouseName].filter(Boolean).join(' · ')}</dd>
        </div>
        <div className="dialog-summary-total">
          <dt>{label('payment.amount')}</dt>
          <dd>
            <MoneyText amount={expense.amount} currency={expense.currency} />
          </dd>
        </div>
      </dl>
    </ReverseForm>
  )
}
