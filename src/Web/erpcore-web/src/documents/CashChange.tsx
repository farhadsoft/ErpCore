import { useState } from 'react'
import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { message, type MessageKey } from '../i18n/locale'
import { addDecimals } from '../journal/decimal'
import { normalizeDecimal } from '../metadata/fields'
import { opposite } from '../tills/TillAfter'
import { DecimalInput } from './DecimalInput'
import { showTyped } from './draft'

/**
 * "Money received" and the change to give back, for a payment in cash (ERPCO-762). For the person at the till only: nothing
 * of it is sent or stored, and it may be left empty. `amount` is the wire decimal the payment takes.
 */
export function CashChange({ amount, currency }: { amount: string; currency: string }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const [received, setReceived] = useState('')
  // Null while either figure is not a number: nothing is said then.
  const back = addDecimals([normalizeDecimal(received.trim()), opposite(amount)])
  const short = back?.startsWith('-') === true

  return (
    <>
      <label>
        {label('payment.received')}
        <DecimalInput
          label={label('payment.received')}
          value={received}
          show={(wire) => showTyped(wire, format)}
          onChange={setReceived}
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
