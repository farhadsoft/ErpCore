import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message } from '../i18n/locale'
import type { Expense } from './api'
import { articleName, PAID_FROM } from './expenseText'

/** The newest expenses of one date, for a member who has to see whether theirs was recorded. */
export function LastExpenses({ date, rows }: { date: string | null; rows: readonly Expense[] }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  return (
    <section className="expense-last">
      <h3>
        {date
          ? intl.formatMessage(message('expense.last'), { date: formatDate(date, format) })
          : intl.formatMessage(message('expense.last.today'))}
      </h3>
      {rows.length === 0 ? (
        <p>{intl.formatMessage(message('expense.last.none'))}</p>
      ) : (
        <ul>
          {rows.map((row) => (
            <li key={row.id}>
              <strong>
                <MoneyText amount={row.amount} currency={row.currency} />
              </strong>{' '}
              {[
                articleName(intl, row.category, row.categoryName),
                intl.formatMessage(message(PAID_FROM[row.method])),
                row.warehouseName,
                row.comment,
                row.number,
              ]
                .filter(Boolean)
                .join(' · ')}
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
