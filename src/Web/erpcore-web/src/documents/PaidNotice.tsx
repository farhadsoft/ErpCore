import { useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { MoneyText } from '../i18n/displayFormat'
import { message, type MessageKey } from '../i18n/locale'
import { PaymentReceipt } from './PaymentReceipt'
import type { ReceiptOf } from './readReceipt'
import type { Change } from './RetailPayDialog'

/**
 * Says that the money is recorded and offers its receipt. It stays until it is closed: the buyer is still at the counter.
 * After a sale paid in cash it also says the change, and Enter closes it (GH #1590).
 */
export function PaidNotice({
  of,
  change,
  focusClose = false,
  onClose,
}: {
  of: ReceiptOf
  change?: Change
  focusClose?: boolean
  onClose: () => void
}) {
  const intl = useIntl()
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  // Counts the presses, so a receipt that could not be read is read again.
  const [press, setPress] = useState(0)
  const [printing, setPrinting] = useState(false)
  const close = useRef<HTMLButtonElement>(null)
  // In an effect, not autoFocus: the payment window goes in the same moment, and until it is gone the page behind it is inert.
  useEffect(() => {
    if (focusClose) close.current?.focus()
  }, [focusClose])
  return (
    <>
      <div className="state-banner paid-notice">
        <span role="status">{text('payment.saved')}</span>
        {change && (
          <span className="cash-change">
            {text('payment.change')}{' '}
            <strong>
              <MoneyText amount={change.amount} currency={change.currency} />
            </strong>
          </span>
        )}
        <button
          type="button"
          className="journal-button primary"
          onClick={() => {
            setPress((count) => count + 1)
            setPrinting(true)
          }}
        >
          {text('print.receipt.action')}
        </button>
        <button ref={close} type="button" className="journal-button" onClick={onClose}>
          {text('print.receipt.close')}
        </button>
      </div>
      {printing && <PaymentReceipt key={press} of={of} onDone={() => setPrinting(false)} />}
    </>
  )
}
