import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { MoneyText } from '../i18n/displayFormat'
import { message } from '../i18n/locale'
import { getJson, withQuery, type Payment } from '../journal/api'
import type { InvoiceDetail } from '../sales/api'
import type { Receivable } from '../sales/payments'
import { isNegative, isPositive } from './PaymentState'

/**
 * Whether money of the invoice was given back and not taken again: null until its rows are read, and when they cannot be.
 * The balance alone cannot tell this: a refunded sale and one never paid both read nothing paid and nothing owed.
 */
function useGivenBack(invoiceId: string | null, receivable: Receivable): boolean | null {
  const [read, setRead] = useState<{ of: Receivable; given: boolean } | null>(null)
  useEffect(() => {
    if (!invoiceId) return
    const abort = new AbortController()
    getJson<Payment[]>(withQuery('/api/payments/payments', { invoiceId }), abort.signal).then(
      (rows) =>
        !abort.signal.aborted &&
        setRead({ of: receivable, given: rows.some((row) => row.kind === 'refund' && !row.reversedById) }),
      () => {},
    )
    return () => abort.abort()
  }, [invoiceId, receivable])
  return invoiceId && read?.of === receivable ? read.given : null
}

/**
 * What a posted credit note means for the buyer's money, said under its toolbar (ERPCO-804): what is to be given back, with the
 * button that gives it, or that the debt went down. The figures are the corrected invoice's. Nothing is said of an invoice
 * that owes nothing either way once money was paid or given back on it.
 */
export function ReturnMoney({
  note,
  receivable,
  retail,
  onRefund,
}: {
  note: InvoiceDetail
  receivable: Receivable
  /** The buyer is a shop's retail buyer, who has no name of their own to say. */
  retail: boolean
  /** Left out for a member who may not give money back. */
  onRefund?: () => void
}) {
  const intl = useIntl()
  const { outstanding, paid, currency } = receivable
  const settled = !isPositive(outstanding) && !isNegative(outstanding)
  const givenBack = useGivenBack(settled && !isPositive(paid) ? (note.correctsInvoiceId ?? null) : null, receivable)
  const sum = (amount: string, of: string) => (
    <strong>
      <MoneyText amount={amount} currency={of} />
    </strong>
  )

  if (isNegative(outstanding)) {
    const values = { sum: sum(outstanding.slice(1), currency), name: note.buyerName ?? note.customerName ?? '' }
    return (
      <div className="state-banner refund-band">
        <span>{intl.formatMessage(message(retail ? 'credit.owed.retail' : 'credit.owed.named'), values)}</span>
        {onRefund && (
          <button type="button" className="journal-button primary" autoFocus onClick={onRefund}>
            {intl.formatMessage(message('refund.title'))}
            <kbd aria-hidden="true">Enter</kbd>
          </button>
        )}
      </div>
    )
  }
  if (settled && (isPositive(paid) || givenBack !== false)) return null
  return (
    <div className="state-banner refund-band">
      <span>{intl.formatMessage(message('credit.debtDown'), { sum: sum(note.gross, note.currency) })}</span>
    </div>
  )
}
