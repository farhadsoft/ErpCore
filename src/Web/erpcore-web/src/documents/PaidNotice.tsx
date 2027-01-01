import { useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { usePhone } from '../components/usePhone'
import { MoneyText } from '../i18n/displayFormat'
import { message, type MessageKey } from '../i18n/locale'
import { PaymentReceipt } from './PaymentReceipt'
import type { ReceiptOf } from './readReceipt'
import type { Change } from './RetailPayDialog'

/**
 * Says that the money is recorded and offers its receipt; after a sale that took no money (`of` is null) it says the sale is
 * confirmed and offers the invoice instead (ERPCO-1018). It stays until it is closed: the buyer is still at the counter.
 * After a sale it also says the change there is, and Enter closes it (GH #1590).
 */
export function PaidNotice({
  of,
  change,
  focusClose = false,
  onNewSale,
  onPrintInvoice,
  onClose,
}: {
  of: ReceiptOf | null
  change?: Change
  focusClose?: boolean
  /** After a sale's money: starts the next customer's sale (ERPCO-993). */
  onNewSale?: () => void
  /** The receipt's place when no money was taken. */
  onPrintInvoice?: () => void
  onClose: () => void
}) {
  const intl = useIntl()
  const phone = usePhone()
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
        <span role="status">{text(of ? 'payment.saved' : 'sale.confirmed')}</span>
        {change && (
          <span className="cash-change">
            {text('payment.change')}{' '}
            <strong>
              <MoneyText amount={change.amount} currency={change.currency} />
            </strong>
          </span>
        )}
        {of ? (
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
        ) : (
          onPrintInvoice && (
            <button type="button" className="journal-button primary" onClick={onPrintInvoice}>
              {text(phone ? 'form.action.show' : 'form.action.print')}
            </button>
          )
        )}
        {onNewSale && (
          <button type="button" className="journal-button" onClick={onNewSale}>
            {text('payment.newSale')}
          </button>
        )}
        <button ref={close} type="button" className="journal-button" onClick={onClose}>
          {text('print.receipt.close')}
        </button>
      </div>
      {printing && of && <PaymentReceipt key={press} of={of} onDone={() => setPrinting(false)} />}
    </>
  )
}
