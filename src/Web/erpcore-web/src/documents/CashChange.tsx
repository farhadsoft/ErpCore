import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { message, type MessageKey } from '../i18n/locale'
import { addDecimals } from '../journal/decimal'
import { amountWire } from '../components/amountMark'
import { opposite } from '../tills/TillAfter'
import { DecimalInput } from './DecimalInput'
import { showTyped } from './draft'

/** The money received less the money taken; below zero when too little was received. */
export const changeBack = (received: string, amount: string) =>
  addDecimals([amountWire(received), opposite(amount)])

/**
 * "Money received" and the change to give back, for a payment in cash (ERPCO-762). For the person at the till only: nothing
 * of it is sent or stored, and it may be left empty. `amount` is the wire decimal the payment takes. The window holds what was
 * typed, so that it can say the change again once the money is taken (GH #1590).
 */
export function CashChange({
  amount,
  currency,
  received,
  onReceived,
}: {
  amount: string
  currency: string
  received: string
  onReceived: (received: string) => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  // Null while either figure is not a number: nothing is said then.
  const back = changeBack(received, amount)
  const short = back?.startsWith('-') === true

  return (
    <>
      <label className="cash-received">
        {label('payment.received')}
        <DecimalInput
          money="aside"
          label={label('payment.received')}
          value={received}
          show={(wire) => showTyped(wire, format)}
          onChange={onReceived}
        />
      </label>
      {/* Always there, so that a screen reader hears the figure arrive and the window does not jump. */}
      <p className="cash-change" role="status">
        {back !== null && (
          <>
            <span>{label(short ? 'payment.short' : 'payment.change')}</span>
            <strong>
              <MoneyText amount={short ? back.slice(1) : back} currency={currency} />
            </strong>
          </>
        )}
      </p>
    </>
  )
}
