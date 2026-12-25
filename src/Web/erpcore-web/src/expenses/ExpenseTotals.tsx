import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney } from '../i18n/format'
import { message } from '../i18n/locale'
import { addDecimals } from '../journal/decimal'
import type { ExpenseList } from './api'
import { articleName } from './expenseText'

/** What was spent on each article, and on all of them: the server's sums over every row of the list, not of one page. What the journal lacks is said, or the total would not agree with it. */
export function ExpenseTotals({ list }: { list: ExpenseList }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const unbooked = list.rows.filter((row) => row.books !== 'posted')
  const amount = addDecimals(unbooked.map((row) => row.amount))
  return (
    <>
      <dl className="expense-totals">
        {list.totals.map((total) => (
          <div key={`${total.category}:${total.categoryName ?? ''}`}>
            <dt>{articleName(intl, total.category, total.categoryName)}</dt>
            <dd>
              <MoneyText amount={total.amount} currency={list.currency} />
            </dd>
          </div>
        ))}
        <div className="expense-totals-all">
          <dt>{intl.formatMessage(message('expense.total'))}</dt>
          <dd>
            <MoneyText amount={list.total} currency={list.currency} />
          </dd>
        </div>
      </dl>
      {unbooked.length > 0 && amount !== null && (
        <p className="expense-unbooked">
          {intl.formatMessage(message('expense.unbooked'), {
            n: unbooked.length,
            amount: formatMoney(amount, list.currency, format),
          })}
        </p>
      )}
    </>
  )
}
