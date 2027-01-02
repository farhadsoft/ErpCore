import { useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { amountWire } from '../components/amountMark'
import { ProblemText } from '../components/ProblemText'
import { DecimalInput } from '../documents/DecimalInput'
import { DocumentDialog } from '../documents/DocumentDialog'
import { showTyped } from '../documents/draft'
import { TillField, useTill } from '../documents/TillField'
import { useFailureText } from '../documents/useFailureText'
import { useLostAnswer } from '../documents/useLostAnswer'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { PAYMENT_METHODS } from '../journal/paymentText'
import { ProblemError } from '../metadata/api'
import type { ActionKeys } from '../sales/actionKeys'
import type { PaymentMethod } from '../sales/payments'
import { giveBackOpeningAdvance, readOpeningAdvances, type OpeningAdvance } from './api'

type Props = {
  advance: OpeningAdvance
  /** The right to undo payments, without which the server gives none of this money back in cash. */
  cash: boolean
  /** The screen's keys: money sent again after a lost answer must reuse its key, also after the dialog was closed. */
  keys: ActionKeys
  onGiven: () => void
  /** `stale`: something was sent, so the list behind may be old. */
  onClose: (stale: boolean) => void
}

/** Money of an old advance given back to its customer. The server dates it and decides how much is left. */
export function AdvanceGiveBack({ advance, cash, keys, onGiven, onClose }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useFailureText()
  const lost = useLostAnswer()
  // Null once it could not be read again: an old figure is not shown as if it were true.
  const [left, setLeft] = useState<string | null>(advance.left)
  const [method, setMethod] = useState<PaymentMethod>(cash ? 'cash' : 'bank')
  const till = useTill(null, method)
  const [amount, setAmount] = useState('')
  const [why, setWhy] = useState('')
  const [error, setError] = useState<Said | null>(null)
  const [tooMuch, setTooMuch] = useState<Said | null>(null)
  const [busy, setBusy] = useState(false)
  const [sent, setSent] = useState(false)
  const label = (key: MessageKey) => intl.formatMessage(message(key))

  async function reread() {
    const next = await readOpeningAdvances(undefined, advance.customerId).then(
      ({ rows }) => rows.find((row) => row.id === advance.id)?.left ?? null,
      () => null,
    )
    setLeft(next)
    return next
  }

  function change(next: () => void) {
    setTooMuch(null)
    setError(null)
    next()
  }

  async function save(event: FormEvent) {
    event.preventDefault()
    // The money is on its way: a second Enter must not send it again.
    if (busy) return
    setTooMuch(null)
    const missing = [!amount.trim() && label('order.money.incomplete'), !why.trim() && label('refusal.payments.reason_invalid')]
    if (missing.some(Boolean)) return setError({ text: missing.filter(Boolean).join(' ') })
    const input = {
      method,
      amount: amountWire(amount),
      reason: why.trim(),
      ...(till.warehouseId && { warehouseId: till.warehouseId }),
    }
    setError(null)
    till.clearRefusal()
    setBusy(true)
    setSent(true)
    try {
      await keys.run(`old-advance-back:${advance.id}:${JSON.stringify(input)}`, (key) => giveBackOpeningAdvance(advance.id, input, key))
      onGiven()
    } catch (cause) {
      await refused(cause)
      setBusy(false)
    }
  }

  async function refused(cause: unknown) {
    const unknown = lost(cause, 'lost.checkList')
    if (unknown) {
      setError(unknown)
      if ((await reread()) !== null) setError(lost(cause, 'lost.checkFigures'))
      return
    }
    if (await till.refused(cause)) return
    if (cause instanceof ProblemError && cause.code === 'payments.opening_advance_exceeds_left') {
      setTooMuch(reason(cause))
      await reread()
      return
    }
    setError(inSentence(reason(cause), (text) => intl.formatMessage(message('refund.failed'), { reason: text })))
  }

  return (
    <DocumentDialog title={label('refund.title')} onClose={() => onClose(sent)}>
      <form noValidate onSubmit={(event) => void save(event)}>
        <dl className="dialog-summary">
          <div>
            <dt>{label('form.field.customer')}</dt>
            <dd>{advance.customerName}</dd>
          </div>
          <div>
            <dt>{label('opening.debt.oldDocument')}</dt>
            <dd>
              {advance.number} · {formatDate(advance.documentDate, format)}
            </dd>
          </div>
          {left !== null && (
            <div className="dialog-summary-total">
              <dt>{label('oldAdvance.leftOf')}</dt>
              <dd>
                <MoneyText amount={left} currency={advance.currency} />
              </dd>
            </div>
          )}
        </dl>
        <div className="dialog-fields">
          <label>
            {label('payment.method')}
            <select
              value={method}
              onChange={(event) =>
                change(() => {
                  setMethod(event.target.value as PaymentMethod)
                  till.clearRefusal()
                })
              }
            >
              {(['cash', 'card', 'bank'] as const).map((each) => (
                <option key={each} value={each}>
                  {label(PAYMENT_METHODS[each])}
                </option>
              ))}
            </select>
          </label>
          <TillField till={till} />
          <label>
            {label('payment.amount')}
            <DecimalInput
              money
              label={label('payment.amount')}
              value={amount}
              invalid={tooMuch !== null}
              describedBy={tooMuch ? 'advance-back-most' : undefined}
              show={(wire) => showTyped(wire, format)}
              onChange={(next) => change(() => setAmount(next))}
            />
          </label>
          {tooMuch && (
            <p id="advance-back-most" role="alert" className="field-error">
              <ProblemText said={tooMuch} />
            </p>
          )}
          <label>
            {label('journal.reverse.reason')}
            <input
              type="text"
              autoComplete="off"
              maxLength={500}
              value={why}
              onChange={(event) => change(() => setWhy(event.target.value))}
            />
          </label>
        </div>
        <p className="dialog-note under">{label('order.money.backNote')}</p>
        <p className="dialog-note">{label('journal.reverse.hintPersonal')}</p>
        {error && (
          <p role="alert" className="error">
            <ProblemText said={error} />
          </p>
        )}
        <div className="modal-actions">
          <span className="dialog-hint">
            <kbd>Tab</kbd> {label('dialog.tabHint')}
          </span>
          <button type="submit" className="journal-button" disabled={busy}>
            {label('refund.title')}
            <kbd aria-hidden="true">Enter</kbd>
          </button>
          <button type="button" className="journal-button" onClick={() => onClose(sent)}>
            {label('journal.confirm.cancel')}
            <kbd aria-hidden="true">Esc</kbd>
          </button>
        </div>
      </form>
    </DocumentDialog>
  )
}
