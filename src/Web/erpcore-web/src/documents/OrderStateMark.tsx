import { useIntl } from 'react-intl'
import { MoneyText } from '../i18n/displayFormat'
import { message, type MessageKey } from '../i18n/locale'
import type { OrderState, OrderStates } from '../sales/orders'
import { useBaseCurrency } from '../settings/useBaseCurrency'
import { MarkIcon } from './PaymentState'

const MARK = { none: 'unpaid', part: 'partial', full: 'paid' } as const

type Of = 'paid' | 'moved' | 'sold'

/** "Paid" uses the words an invoice says of its own payment. */
const word = (of: Of, state: OrderState): MessageKey => (of === 'paid' ? `payment.state.${MARK[state]}` : `order.${of}.${state}`)

/**
 * One state of an order: an empty circle, a half circle or a check, with its words. `short` shows one word in a table's column;
 * the full words stay its accessible name and are what a phone card shows.
 */
export function OrderStateMark({ of, state, short }: { of: Of; state: OrderState; short?: boolean }) {
  const intl = useIntl()
  const long = intl.formatMessage(message(word(of, state)))
  return (
    <span className="order-state" data-state={state}>
      <MarkIcon mark={MARK[state]} />
      {short ? (
        <>
          <span className="order-state-short" aria-hidden="true">
            {intl.formatMessage(message(`order.state.short.${state}`))}
          </span>
          <span className="order-state-long">{long}</span>
        </>
      ) : (
        <span>{long}</span>
      )}
    </span>
  )
}

/** The line under an order's heading: paid (with its amounts), moved and sold. */
export function OrderStateLine({ states }: { states: OrderStates & { sold: OrderState } }) {
  const intl = useIntl()
  const { paid, moved, sold } = states
  const currency = useBaseCurrency(paid !== undefined)
  return (
    <span className="order-states">
      {paid && (
        <span>
          <OrderStateMark of="paid" state={paid.state} />
          {paid.state !== 'none' && (
            <span className="paid-figure">
              <MoneyText amount={paid.amount} currency={currency} /> / <MoneyText amount={paid.total} currency={currency} />
            </span>
          )}
        </span>
      )}
      {moved ? (
        <OrderStateMark of="moved" state={moved} />
      ) : (
        <span>
          {intl.formatMessage(message('order.moved.column'))}: {intl.formatMessage(message('sales.missing'))}
        </span>
      )}
      <OrderStateMark of="sold" state={sold} />
    </span>
  )
}

/** An empty line of the same height. On a phone each state takes its own row, and without "paid" there are two. */
export function OrderStateRoom({ rows }: { rows: number }) {
  return (
    <span className="order-states" aria-hidden="true">
      {Array.from({ length: rows }, (_, at) => (
        <span key={at}>{'\u00a0'}</span>
      ))}
    </span>
  )
}
