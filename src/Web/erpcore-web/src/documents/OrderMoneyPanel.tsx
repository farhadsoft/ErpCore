import { useId } from 'react'
import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { addDecimals } from '../journal/decimal'
import type { AdvanceRow, OrderAdvances } from '../sales/advances'
import { FormButton } from './DocumentChrome'
import { above } from './useOrderMoney'

/** What a row of the order's money is: an advance, money returned, or the undoing of one of them. */
function entryKey(row: AdvanceRow): MessageKey {
  if (row.reversesId) return 'journal.entry.reversal'
  return row.kind === 'refund' ? 'journal.entry.refund' : 'order.money.entry.advance'
}

/** A row may be undone once, an undo never; money taken only while the order still holds that much. */
function mayUndo(row: AdvanceRow, held: string): boolean {
  if (row.reversesId || row.reversedById) return false
  return row.kind === 'refund' || addDecimals([held, `-${row.amount}`])?.startsWith('-') === false
}

type Props = {
  money: OrderAdvances
  /** Why nothing is done with the money now, or null. */
  offReason: string | null
  /** Absent when the member may not, or there is nothing to take or give back. */
  onTake?: () => void
  onGiveBack?: () => void
  /** Absent for a member who may not undo. */
  onReverse?: (row: AdvanceRow) => void
}

/** "Money on this order": what is held, and every row taken, given back or undone. Every figure is the server's. */
export function OrderMoneyPanel({ money, offReason, onTake, onGiveBack, onReverse }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const title = useId()
  const label = (key: MessageKey) => intl.formatMessage(message(key))

  return (
    <section className="order-money records" aria-labelledby={title}>
      <div className="order-money-head">
        <h3 id={title}>{label('order.money.title')}</h3>
        <span>
          {label('order.money.held')}:{' '}
          <strong>
            <MoneyText amount={money.held} currency={money.currency} />
          </strong>
        </span>
        <span className="order-money-actions">
          {onTake && <FormButton text={label('payment.title')} offReason={offReason} onClick={onTake} />}
          {onGiveBack && above(money.held) && <FormButton text={label('refund.title')} offReason={offReason} onClick={onGiveBack} />}
        </span>
      </div>
      <table className="document-lines movements order-money-rows" aria-labelledby={title}>
        <thead>
          <tr>
            <th scope="col">{label('journal.column.date')}</th>
            <th scope="col">{label('order.money.column.entry')}</th>
            <th scope="col">{label('journal.column.method')}</th>
            <th scope="col" className="amount">
              {label('journal.column.amount')}
            </th>
            {onReverse && <th scope="col" aria-label={label('journal.action.reverse')} />}
          </tr>
        </thead>
        <tbody>
          {/* The server answers newest first; a document reads from the top down. */}
          {[...money.rows].reverse().map((row) => (
            <tr key={row.id} className={row.reversedById ? 'muted' : undefined}>
              <td className="when">{formatDate(row.date, format)}</td>
              <td className="what">
                {label(entryKey(row))}
                {row.reversedById && ` · ${label('journal.entry.reversed')}`}
              </td>
              <td className="how">{label(`journal.method.${row.method}`)}</td>
              <td className="amount">
                <MoneyText amount={row.amount} currency={row.currency} />
              </td>
              {onReverse && (
                <td className="act">
                  {mayUndo(row, money.held) && (
                    <FormButton text={label('journal.action.reverse')} offReason={offReason} onClick={() => onReverse(row)} />
                  )}
                </td>
              )}
            </tr>
          ))}
        </tbody>
      </table>
    </section>
  )
}
