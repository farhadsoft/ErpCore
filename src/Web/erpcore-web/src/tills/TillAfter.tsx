import { useIntl } from 'react-intl'
import { MoneyText } from '../i18n/displayFormat'
import { message } from '../i18n/locale'
import { addDecimals } from '../journal/decimal'

/** A positive amount as the server takes it. */
export const AMOUNT = /^\d+(\.\d+)?$/

/** The same amount the other way. */
export const opposite = (amount: string) => (/^-?0+(\.0+)?$/.test(amount) ? amount : amount.startsWith('-') ? amount.slice(1) : `-${amount}`)

/**
 * What a till holds now and what it would hold after the amount typed, and a warning when that is below zero: the server takes
 * such a record and answers no balance, so the window is the only place that can say it.
 */
export function TillAfter({ name, balance, change, currency }: { name: string; balance: string; change: string | null; currency: string }) {
  const intl = useIntl()
  const after = change === null ? null : addDecimals([balance, change])
  return (
    <>
      <p className="till-after">
        <span>{name}</span>
        <span>
          <MoneyText amount={balance} currency={currency} />
          {after !== null && (
            <>
              <span aria-hidden="true"> → </span>
              <span className="visually-hidden"> {intl.formatMessage(message('move.after'))} </span>
              <strong>
                <MoneyText amount={after} currency={currency} />
              </strong>
            </>
          )}
        </span>
      </p>
      {/* Only money going out can be what takes a till below zero. */}
      {change?.startsWith('-') && after?.startsWith('-') && (
        <p role="status" className="undo-warn">
          {intl.formatMessage(message('move.below'), { name })}
        </p>
      )}
    </>
  )
}
