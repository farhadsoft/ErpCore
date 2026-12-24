import { useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { ProblemText } from '../components/ProblemText'
import { DocumentDialog } from '../documents/DocumentDialog'
import { useFailureText } from '../documents/useFailureText'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { Said } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import type { ActionKeys } from '../sales/actionKeys'
import { reverseEntry } from '../sales/payments'
import { useCompanyToday } from '../today'
import type { Payment } from './api'
import { PAYMENT_METHODS } from './paymentText'

/** The refusals that belong to the date field. */
const ON_DATE = [
  'payments.date_invalid',
  'payments.reverse_date_early',
  'payments.reverse_date_future',
  'identity.period_closed',
]
/** The row is not what the list shows: pressing again cannot help, and the list is read again. */
const STALE = [
  'payments.already_reversed',
  'payments.not_reversible',
  'payments.payment_not_found',
  'payments.refund_not_found',
]

type Props = {
  payment: Payment
  /** The invoice the money belongs to. */
  invoiceNumber: string
  /** The journal's keys: an undo repeated after a lost answer must reuse its key, also after the dialog was closed. */
  keys: ActionKeys
  onReversed: (undo: Payment) => void
  onClose: (stale: boolean) => void
}

type Errors = { date?: Said; reason?: Said; other?: Said }

/** Takes back a payment or a refund recorded by mistake: a date and a reason, and the server books the opposite. */
export function ReverseDialog({ payment, invoiceNumber, keys, onReversed, onClose }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const failure = useFailureText()
  const [date, setDate] = useState('')
  // The company's today, or the record's own date when that is later: the server takes nothing after the later of the two.
  const today = useCompanyToday((day) => {
    if (day) setDate((typed) => typed || (day > payment.paymentDate ? day : payment.paymentDate))
  })
  const [reason, setReason] = useState('')
  const [errors, setErrors] = useState<Errors>({})
  const [stale, setStale] = useState(false)
  const [busy, setBusy] = useState(false)
  const refund = payment.kind === 'refund'
  const label = (key: MessageKey) => intl.formatMessage(message(key))

  async function save(event: FormEvent) {
    event.preventDefault()
    // The undo is on its way: a second Enter must not send it again.
    if (busy || stale) return
    const input = { date, reason: reason.trim() }
    const missing: Errors = {
      date: input.date ? undefined : { text: label('refusal.payments.date_invalid') },
      reason: input.reason ? undefined : { text: label('refusal.payments.reason_invalid') },
    }
    setErrors(missing)
    if (missing.date || missing.reason) return
    setBusy(true)
    try {
      onReversed(await keys.run(`reverse:${payment.id}:${JSON.stringify(input)}`, (key) => reverseEntry(payment, input, key)))
    } catch (cause) {
      const code = (cause instanceof ProblemError && cause.code) || ''
      const text = failure(cause)
      setErrors(ON_DATE.includes(code) ? { date: text } : code === 'payments.reason_invalid' ? { reason: text } : { other: text })
      setStale(STALE.includes(code))
      setBusy(false)
    }
  }

  const close = () => onClose(stale)

  return (
    <DocumentDialog title={label(refund ? 'journal.reverse.titleRefund' : 'journal.reverse.titlePayment')} onClose={close}>
      <form noValidate onSubmit={(event) => void save(event)}>
        <dl className="dialog-summary">
          <div>
            <dt>{label('confirm.detail.document')}</dt>
            <dd>{invoiceNumber}</dd>
          </div>
          <div>
            <dt>{label('payment.date')}</dt>
            <dd>{formatDate(payment.paymentDate, format)}</dd>
          </div>
          <div>
            <dt>{label('payment.method')}</dt>
            <dd>{label(PAYMENT_METHODS[payment.method])}</dd>
          </div>
          <div className="dialog-summary-total">
            <dt>{label(refund ? 'journal.reverse.amountReturned' : 'payment.amount')}</dt>
            <dd>
              {/* A refund's row carries a minus; the question is about the money that was given. */}
              <MoneyText amount={payment.amount.replace(/^-/, '')} currency={payment.currency} />
            </dd>
          </div>
        </dl>
        <div className="dialog-fields">
          <div className="field">
            <label htmlFor="reverse-date">{label('journal.reverse.date')}</label>
            <input
              id="reverse-date"
              type="date"
              value={date}
              aria-invalid={errors.date ? true : undefined}
              aria-describedby={errors.date ? 'reverse-date-error' : undefined}
              onChange={(event) => setDate(event.target.value)}
            />
            {errors.date && (
              <p id="reverse-date-error" role="alert" className="field-error">
                <ProblemText said={errors.date} />
              </p>
            )}
          </div>
          <div className="field">
            <label htmlFor="reverse-reason">{label('journal.reverse.reason')}</label>
            <input
              id="reverse-reason"
              type="text"
              autoFocus
              autoComplete="off"
              maxLength={500}
              value={reason}
              aria-invalid={errors.reason ? true : undefined}
              aria-describedby={errors.reason ? 'reverse-reason-error' : undefined}
              onChange={(event) => setReason(event.target.value)}
            />
            {errors.reason && (
              <p id="reverse-reason-error" role="alert" className="field-error">
                <ProblemText said={errors.reason} />
              </p>
            )}
          </div>
        </div>
        <p className="dialog-note under strong">{label(refund ? 'journal.reverse.hintRefund' : 'journal.reverse.hintPayment')}</p>
        <p className="dialog-note under">{label('journal.reverse.hintPersonal')}</p>
        {!refund && today && payment.paymentDate.slice(0, 4) < today.slice(0, 4) && (
          <p role="status" className="undo-warn">
            {label('journal.reverse.earlierYear')}
          </p>
        )}
        {errors.other && (
          <p role="alert" className="error">
            <ProblemText said={errors.other} />
          </p>
        )}
        <div className="modal-actions">
          <span className="dialog-hint">
            <kbd>Tab</kbd> {label('dialog.tabHint')}
          </span>
          <button type="submit" className="journal-button" disabled={busy || stale}>
            {label('journal.action.reverse')}
            <kbd aria-hidden="true">Enter</kbd>
          </button>
          <button type="button" className="journal-button" onClick={close}>
            {label('journal.confirm.cancel')}
            <kbd aria-hidden="true">Esc</kbd>
          </button>
        </div>
      </form>
    </DocumentDialog>
  )
}
