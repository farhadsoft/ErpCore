import { useId } from 'react'
import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { addDecimals } from '../journal/decimal'
import type { AdvanceApplication, AdvanceRow, OrderAdvances } from '../sales/advances'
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

type Entry = { advance: AdvanceRow } | { use: AdvanceApplication }

const enteredAt = (entry: Entry) => ('advance' in entry ? entry.advance : entry.use).createdAt

/** The money's own rows and the invoices' uses of it in one list, oldest first: a document reads from the top down. */
function inOrder(money: OrderAdvances): Entry[] {
  // The server answers the rows newest first. Its times are all UTC, so they compare as text.
  const entries: Entry[] = [...[...money.rows].reverse().map((advance) => ({ advance })), ...money.applications.map((use) => ({ use }))]
  return entries.sort((a, b) => (enteredAt(a) < enteredAt(b) ? -1 : enteredAt(a) > enteredAt(b) ? 1 : 0))
}

/** The server counts a use as positive; here it takes from what is held. */
const opposite = (amount: string) => (amount.startsWith('-') ? amount.slice(1) : `-${amount}`)

type Props = {
  money: OrderAdvances
  /** The numbers of the invoices the money was used on, by id; one the member may not see is missing. */
  invoiceNumbers: ReadonlyMap<string, string>
  /** Why nothing is done with the money now, or null. */
  offReason: string | null
  /** Absent when the member may not, or there is nothing to take or give back. */
  onTake?: () => void
  onGiveBack?: () => void
  /** Absent for a member who may not undo. */
  onReverse?: (row: AdvanceRow) => void
  onTakeBack?: (use: AdvanceApplication) => void
}

/** "Money on this order": what is held, and every row taken, given back, used or undone. Every figure is the server's. */
export function OrderMoneyPanel({ money, invoiceNumbers, offReason, onTake, onGiveBack, onReverse, onTakeBack }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const title = useId()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  // Undo and take back are the same right, and share the column their buttons stand in.
  const acts = onReverse !== undefined || onTakeBack !== undefined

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
            {acts && <th scope="col" aria-label={label('journal.action.cancelRecord')} />}
          </tr>
        </thead>
        <tbody>
          {inOrder(money).map((entry) => {
            if ('use' in entry) {
              const { use } = entry
              return (
                <tr key={use.id} className={use.reversedById ? 'muted' : undefined}>
                  <td className="when">{formatDate(use.date, format)}</td>
                  <td className="what">
                    {intl.formatMessage(message(use.reversesId ? 'order.money.takenBack' : 'order.money.used'), {
                      invoice: invoiceNumbers.get(use.invoiceId) ?? label('sales.missing'),
                    })}
                  </td>
                  <td className="how" />
                  <td className="amount">
                    <MoneyText amount={opposite(use.amount)} currency={money.currency} />
                  </td>
                  {acts && (
                    <td className="act">
                      {onTakeBack && !use.reversesId && !use.reversedById && (
                        <FormButton text={label('order.money.takeBack')} offReason={offReason} onClick={() => onTakeBack(use)} />
                      )}
                    </td>
                  )}
                </tr>
              )
            }
            const row = entry.advance
            return (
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
                {acts && (
                  <td className="act">
                    {onReverse && mayUndo(row, money.held) && (
                      <FormButton text={label(row.kind === 'refund' ? 'journal.action.cancelRecord' : 'journal.action.reverse')} offReason={offReason} onClick={() => onReverse(row)} />
                    )}
                  </td>
                )}
              </tr>
            )
          })}
        </tbody>
      </table>
    </section>
  )
}
