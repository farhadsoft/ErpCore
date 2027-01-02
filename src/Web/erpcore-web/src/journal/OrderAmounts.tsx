import { useIntl } from 'react-intl'
import { MoneyText } from '../i18n/displayFormat'
import { message, type MessageKey } from '../i18n/locale'
import { useRecordNames } from '../metadata/useRecordNames'
import type { HeldOpeningAdvance, OrderAmount } from './api'

type Props = {
  /** What the table lists, for a screen reader. */
  name: string
  amountLabel: MessageKey
  orders: readonly OrderAmount[]
  /** Advances from the old program, which belong to no order: listed after the orders. */
  oldAdvances?: readonly HeldOpeningAdvance[]
  /** The server's sum of the rows. */
  total: string
  currency: string
  /** Opens an order; left out for someone who may not read orders. */
  onOpenOrder?: (id: string) => void
}

/** Customer orders with one amount each, and their total. */
export function OrderAmounts({ name, amountLabel, orders, oldAdvances = [], total, currency, onOpenOrder }: Props) {
  const intl = useIntl()
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const missing = t('sales.missing')
  // Empty for someone who may not read customers.
  const customers = useRecordNames(
    'customer',
    [...orders, ...oldAdvances].map((row) => row.customerId),
  )

  return (
    <table className="journal-table order-amounts" data-cards aria-label={name}>
      <thead>
        <tr>
          <th scope="col">{t('journal.column.order')}</th>
          <th scope="col">{t('journal.column.customer')}</th>
          <th scope="col" className="amount">
            {t(amountLabel)}
          </th>
        </tr>
      </thead>
      <tbody>
        {orders.map((order) => {
          const customer = customers[order.customerId] || missing
          return (
            <tr key={order.orderId}>
              <td data-card="title" data-label={t('journal.column.order')}>
                {onOpenOrder ? (
                  <button type="button" className="link-button" onClick={() => onOpenOrder(order.orderId)}>
                    {order.number ?? missing}
                  </button>
                ) : (
                  (order.number ?? missing)
                )}
              </td>
              <td data-label={t('journal.column.customer')} data-empty={customer === missing || undefined}>
                {customer}
              </td>
              <td className="amount" data-card="amount" data-label={t(amountLabel)}>
                <MoneyText amount={order.amount} currency={currency} />
              </td>
            </tr>
          )
        })}
        {oldAdvances.map((advance) => {
          const customer = customers[advance.customerId] || missing
          return (
            <tr key={advance.id}>
              <td data-card="title" data-label={t('journal.column.order')}>
                {advance.number} <span className="muted">{t('held.oldAdvance')}</span>
              </td>
              <td data-label={t('journal.column.customer')} data-empty={customer === missing || undefined}>
                {customer}
              </td>
              <td className="amount" data-card="amount" data-label={t(amountLabel)}>
                <MoneyText amount={advance.amount} currency={currency} />
              </td>
            </tr>
          )
        })}
      </tbody>
      <tfoot>
        <tr>
          <th scope="row" colSpan={2}>
            {t('dayTotal.total')}
          </th>
          <td className="amount">
            <MoneyText amount={total} currency={currency} />
          </td>
        </tr>
      </tfoot>
    </table>
  )
}
