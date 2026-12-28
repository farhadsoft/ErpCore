import { useState } from 'react'
import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import { PaymentReceipt } from './PaymentReceipt'
import type { ReceiptOf } from './readReceipt'

/** Says that the money is recorded and offers its receipt. It stays until it is closed: the buyer is still at the counter. */
export function PaidNotice({ of, onClose }: { of: ReceiptOf; onClose: () => void }) {
  const intl = useIntl()
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  // Counts the presses, so a receipt that could not be read is read again.
  const [press, setPress] = useState(0)
  const [printing, setPrinting] = useState(false)
  return (
    <>
      <div className="state-banner paid-notice">
        <span role="status">{text('payment.saved')}</span>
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
        <button type="button" className="journal-button" onClick={onClose}>
          {text('print.receipt.close')}
        </button>
      </div>
      {printing && <PaymentReceipt key={press} of={of} onDone={() => setPrinting(false)} />}
    </>
  )
}
