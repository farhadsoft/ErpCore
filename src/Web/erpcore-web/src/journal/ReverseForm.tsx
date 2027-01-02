import { useState, type FormEvent, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { ProblemText } from '../components/ProblemText'
import { DocumentDialog } from '../documents/DocumentDialog'
import { useFailureText } from '../documents/useFailureText'
import { useLostAnswer } from '../documents/useLostAnswer'
import { message, type MessageKey } from '../i18n/locale'
import type { Said } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import type { ActionKeys } from '../sales/actionKeys'
import { useCompanyToday, useOwnDayOnly } from '../today'

/** The refusals that belong to the date field. */
const ON_DATE = [
  'payments.date_invalid',
  'payments.reverse_date_early',
  'payments.reverse_date_future',
  'payments.date_not_today',
  'identity.period_closed',
]
/** The row is not what the list shows: pressing again cannot help, and the list is read again. */
const STALE = [
  'payments.already_reversed',
  'payments.not_reversible',
  'payments.payment_not_found',
  'payments.refund_not_found',
  'payments.expense_not_found',
  'payments.opening_not_found',
  'payments.opening_debt_not_found',
  'payments.opening_debt_reversed',
  'payments.opening_debt_not_booked',
  'payments.opening_debt_has_payments',
  'payments.opening_advance_not_found',
  'payments.opening_advance_in_use',
  'payments.advance_not_found',
  'payments.move_not_found',
  'payments.supplier_payment_not_found',
  'payments.supplier_debt_not_found',
]

type Props<Undo> = {
  title: MessageKey
  /** The row being taken back: its id and its own date. */
  record: { id: string; date: string }
  /** The server dates this undo today and takes no date: it is shown, not asked for. */
  fixedDate?: boolean
  /** The date starts on the row's own date, not on today: the undo then clears what the row closed as of that day. */
  fromRecordDate?: boolean
  /** What the row says, above the fields. */
  children: ReactNode
  /** The notes under the fields. */
  hint: MessageKey
  personalHint: MessageKey
  /** False where `hint` already says that both records stay, and where nothing is cancelled. */
  ledgerNote?: boolean
  /** No date is asked for and `send` gets an empty one. `closed` says what a closed period means where the undo takes the row's own date. */
  undated?: { closed?: MessageKey }
  /** The word on the button that does it, where "Reverse" is not it. */
  action?: MessageKey
  /** Said when the row is from an earlier year. */
  earlierYear?: MessageKey
  send: (input: { date: string; reason: string }, idempotencyKey: string) => Promise<Undo>
  /** The journal's keys: an undo repeated after a lost answer must reuse its key, also after the dialog was closed. */
  keys: ActionKeys
  onReversed: (undo: Undo) => void
  onClose: (stale: boolean) => void
}

type Errors = { date?: Said; reason?: Said; other?: Said }

/** The question before money recorded by mistake is taken back: a date and a reason, and the server books the opposite. */
export function ReverseForm<Undo>({
  title,
  record,
  fixedDate = false,
  fromRecordDate = false,
  children,
  hint,
  personalHint,
  ledgerNote = true,
  undated,
  action = 'journal.action.reverse',
  earlierYear,
  send,
  keys,
  onReversed,
  onClose,
}: Props<Undo>) {
  const intl = useIntl()
  const failure = useFailureText()
  const lostAnswer = useLostAnswer()
  const [date, setDate] = useState('')
  // The company's today, or the record's own date when that is later: the server takes nothing after the later of the two.
  const today = useCompanyToday((day) => {
    if (day) setDate((typed) => typed || (fixedDate || (!fromRecordDate && day > record.date) ? day : record.date))
  }, !undated)
  // A member limited to shops undoes on that same day only.
  const ownDay = useOwnDayOnly(today && (today > record.date ? today : record.date))
  const [reason, setReason] = useState('')
  const [errors, setErrors] = useState<Errors>({})
  const [stale, setStale] = useState(false)
  // No answer came: the undo may be booked, so closing reads the list again.
  const [lost, setLost] = useState(false)
  const [busy, setBusy] = useState(false)
  const label = (key: MessageKey) => intl.formatMessage(message(key))

  async function save(event: FormEvent) {
    event.preventDefault()
    // The undo is on its way: a second Enter must not send it again.
    if (busy || stale) return
    const input = { date, reason: reason.trim() }
    const missing: Errors = {
      date: input.date || undated || fixedDate ? undefined : { text: label('refusal.payments.date_invalid') },
      reason: input.reason ? undefined : { text: label('refusal.payments.reason_invalid') },
    }
    setErrors(missing)
    if (missing.date || missing.reason) return
    setBusy(true)
    try {
      onReversed(await keys.run(`reverse:${record.id}:${JSON.stringify(input)}`, (key) => send(input, key)))
    } catch (cause) {
      const unknown = lostAnswer(cause, 'lost.checkList')
      if (unknown) {
        setLost(true)
        setErrors({ other: unknown })
        setBusy(false)
        return
      }
      const code = (cause instanceof ProblemError && cause.code) || ''
      const text = undated?.closed && code === 'identity.period_closed' ? { text: label(undated.closed) } : failure(cause)
      setErrors(ON_DATE.includes(code) && !undated ? { date: text } : code === 'payments.reason_invalid' ? { reason: text } : { other: text })
      setStale(STALE.includes(code))
      setBusy(false)
    }
  }

  const close = () => onClose(stale || lost)

  return (
    <DocumentDialog title={label(title)} onClose={close}>
      <form noValidate onSubmit={(event) => void save(event)}>
        {children}
        <div className="dialog-fields">
          {!undated && (
            <div className="field">
              <label htmlFor="reverse-date">{label('journal.reverse.date')}</label>
              <input
                id="reverse-date"
                type="date"
                {...ownDay}
                readOnly={fixedDate}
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
          )}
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
        <p className="dialog-note under strong">{label(hint)}</p>
        {ledgerNote && <p className="dialog-note under">{label('journal.reverse.ledgerNote')}</p>}
        <p className="dialog-note under">{label(personalHint)}</p>
        {earlierYear && today && record.date.slice(0, 4) < today.slice(0, 4) && (
          <p role="status" className="undo-warn">
            {label(earlierYear)}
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
            {label(action)}
            <kbd aria-hidden="true">Enter</kbd>
          </button>
          <button type="button" className="journal-button" onClick={close}>
            {label('form.close')}
            <kbd aria-hidden="true">Esc</kbd>
          </button>
        </div>
      </form>
    </DocumentDialog>
  )
}
