import { useId, useRef, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { ProblemText } from '../components/ProblemText'
import { Banner } from '../components/states'
import { DocumentDialog } from '../documents/DocumentDialog'
import { FormButton } from '../documents/DocumentChrome'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatDateTime, formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { addDecimals, totalsByCurrency } from '../journal/decimal'
import { useMemberNames } from '../journal/useMemberNames'
import { ProblemError, type PaymentName } from '../metadata/api'
import type { useRecordSummaries } from '../metadata/useRecordNames'
import { quantityText } from '../reporting/quantityText'
import { ActionKeys, answerLost } from '../sales/actionKeys'
import { cancelReceipt, getStockDocument, type StockDocument } from './api'
import type { OpenItem } from './StockPostingForm'
import { useInventoryFailure } from './useInventoryFailure'
import { withTrace } from './withTrace'

type Products = ReturnType<typeof useRecordSummaries>

/** The refusals another press cannot change: the list and the reason give way to the sentence, and only "Close" is left. */
const FINAL: ReadonlySet<string> = new Set([
  'inventory.cancel_already_cancelled',
  'inventory.cancel_not_receipt',
  'inventory.cancel_not_enough_stock',
  'inventory.cancel_counted_after',
  'inventory.cancel_entry_reversed',
  'inventory.cancel_paid',
  'inventory.cancel_no_value',
  'inventory.cancel_debt_unknown',
  'inventory.cancel_period_closed',
])

/** "Cancel document" on a posted goods receipt, for who holds the right, and the question it opens (ERPCO-713). */
export function CancelReceiptButton({
  document,
  products,
  warehouse,
  openItem,
  onChange,
}: {
  document: StockDocument
  products: Products
  /** The receipt's warehouse by name, when the list of warehouses holds it. */
  warehouse?: string
  openItem?: OpenItem
  onChange: (document: StockDocument) => void
}) {
  const intl = useIntl()
  const { user } = useAuth()
  const failure = useInventoryFailure()
  const [asking, setAsking] = useState(false)
  const [unread, setUnread] = useState<Said | null>(null)

  if (document.status !== 'posted' || document.cancelledAt || !can(user, 'inventory.receipt.cancel')) return null

  function close(stale: boolean) {
    setAsking(false)
    // It may have been cancelled meanwhile: show what it is now.
    if (stale) {
      getStockDocument(document.id, new AbortController().signal).then(onChange, (cause: unknown) => setUnread(failure(cause)))
    }
  }

  return (
    <>
      <FormButton
        text={intl.formatMessage(message('openingStock.cancel'))}
        onClick={() => {
          setUnread(null)
          setAsking(true)
        }}
      />
      {unread && (
        <span role="alert" className="error">
          {intl.formatMessage(message('form.loadFailed'), { reason: unread.text })}
        </span>
      )}
      {asking && (
        <CancelReceiptDialog
          document={document}
          products={products}
          warehouse={warehouse}
          openItem={openItem}
          onCancelled={onChange}
          onClose={close}
        />
      )}
    </>
  )
}

/**
 * What cancelling takes back, and why it is done. One `Idempotency-Key` serves while no answer comes; a refusal ends it.
 */
function CancelReceiptDialog({
  document,
  products,
  warehouse,
  openItem,
  onCancelled,
  onClose,
}: {
  document: StockDocument
  products: Products
  warehouse?: string
  openItem?: OpenItem
  onCancelled: (document: StockDocument) => void
  /** `stale`: the receipt may not be what the screen shows. */
  onClose: (stale: boolean) => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const failure = useInventoryFailure()
  const id = useId()
  const [keys] = useState(() => new ActionKeys())
  const sending = useRef(false)
  const [reason, setReason] = useState('')
  const [missing, setMissing] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<Said | null>(null)
  const [refusal, setRefusal] = useState<{ said: Said; code: string; payments?: PaymentName[] } | null>(null)
  const [stale, setStale] = useState(false)
  const text = (key: MessageKey) => intl.formatMessage(message(key))

  const sums = totalsByCurrency(document.lines.flatMap((line) => (line.totalCost ? [line.totalCost] : [])))
  // A receipt is kept in the base currency; a user who is not shown costs gets no sum.
  const total = sums.length === 1 && sums[0].total !== null ? formatMoney(sums[0].total, sums[0].currency, format) : null
  const taken = [...new Set(document.lines.map((line) => line.productId))].map((productId) => ({
    productId,
    quantity: addDecimals(document.lines.filter((line) => line.productId === productId).map((line) => line.quantity)),
  }))
  const about = [document.number, document.supplierName, formatDate(document.documentDate, format)].filter(Boolean).join(' · ')
  const close = () => onClose(stale || busy)
  // The goods have left the warehouse: which one, and what to do about it (rule 174). Said on each render, because the
  // list of warehouses has its own answer and may give the name after the refusal.
  const next =
    refusal?.code === 'inventory.cancel_not_enough_stock'
      ? intl.formatMessage(message('cancelReceipt.returnFirst'), { hasName: warehouse ? 'yes' : 'no', warehouse })
      : undefined

  // A payment named by the refusal leads to the payments to suppliers of its day.
  const payments = refusal?.payments
  const toPayment =
    payments && openItem
      ? (index: number) => {
          close()
          openItem('cash', 'cash.supplierPayments', payments[index].date)
        }
      : undefined

  async function send(event: FormEvent) {
    event.preventDefault()
    if (sending.current) return
    // The server takes no line break in a reason, and the box lets Enter add one.
    const typed = reason.replace(/\s+/g, ' ').trim()
    setMissing(!typed)
    if (!typed) return
    sending.current = true
    setError(null)
    setBusy(true)
    try {
      onCancelled(await keys.run(typed, (key) => cancelReceipt(document.id, typed, key)))
      return
    } catch (cause) {
      const code = cause instanceof ProblemError ? cause.code : undefined
      if (code && FINAL.has(code)) {
        setRefusal({ said: failure(cause), code, payments: (cause as ProblemError).paidBy?.payments })
        if (code === 'inventory.cancel_already_cancelled') setStale(true)
      } else {
        const lost = answerLost(cause)
        if (lost) setStale(true)
        const said = inSentence(failure(cause), (words) =>
          intl.formatMessage(message(lost ? 'openingStock.cancel.unknown' : 'openingStock.cancel.failed'), { reason: words }),
        )
        setError(withTrace(said, cause))
      }
    }
    sending.current = false
    setBusy(false)
  }

  return (
    <DocumentDialog title={text('openingStock.cancel.title')} onClose={close} className="cancel-receipt">
      <form noValidate onSubmit={(event) => void send(event)}>
        <p className="cancel-receipt-head">
          {total && <strong>{total}</strong>}
          <span>{about}</span>
        </p>
        {refusal ? (
          <>
            <div role="alert" className="cancel-receipt-refusal">
              <ProblemText said={next ? { ...refusal.said, next } : refusal.said} onItem={toPayment} />
            </div>
            <div className="modal-actions">
              <button type="button" className="journal-button primary" autoFocus onClick={close}>
                {text('form.close')}
                <kbd aria-hidden="true">Esc</kbd>
              </button>
            </div>
          </>
        ) : (
          <>
            <ul className="cancel-receipt-effects">
              {taken.map(({ productId, quantity }) => (
                <li key={productId}>
                  {intl.formatMessage(message('cancelReceipt.leaves'), {
                    product: products[productId]?.name || text('sales.missing'),
                    quantity: quantityText(intl, format, quantity, products[productId]?.unit ?? null),
                  })}
                </li>
              ))}
              {document.supplierName && total && (
                <li>{intl.formatMessage(message('cancelReceipt.owed'), { supplier: document.supplierName, total })}</li>
              )}
              <li>{text('cancelReceipt.kept')}</li>
            </ul>
            <div className="cancel-receipt-reason">
              <label htmlFor={`${id}reason`}>{text('journal.reverse.reason')}</label>
              <textarea
                id={`${id}reason`}
                rows={2}
                maxLength={500}
                autoFocus
                value={reason}
                aria-invalid={missing ? true : undefined}
                aria-describedby={missing ? `${id}missing` : undefined}
                onChange={(event) => setReason(event.target.value)}
              />
              {missing && (
                <p id={`${id}missing`} role="alert" className="field-error">
                  {text('cancelReceipt.reasonMissing')}
                </p>
              )}
            </div>
            {error && (
              <p role="alert" className="error">
                <ProblemText said={error} />
              </p>
            )}
            <div className="modal-actions">
              <button type="submit" className="journal-button" disabled={busy}>
                {text('openingStock.cancel')}
              </button>
              <button type="button" className="journal-button" onClick={close}>
                {text('form.close')}
                <kbd aria-hidden="true">Esc</kbd>
              </button>
            </div>
          </>
        )}
      </form>
    </DocumentDialog>
  )
}

/** The line under a cancelled receipt's bar: who cancelled it, when and why. */
export function CancelledReceiptNotice({ document }: { document: StockDocument }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const members = useMemberNames(!!document.cancelledBy)
  const email = document.cancelledBy ? members.get(document.cancelledBy) : undefined
  return (
    <Banner role="status">
      {intl.formatMessage(message('cancelReceipt.cancelled'), {
        when: document.cancelledAt ? formatDateTime(document.cancelledAt, format) : '',
        who: email ? ` (${email})` : '',
        reason: document.cancelReason || intl.formatMessage(message('sales.missing')),
      })}
    </Banner>
  )
}
