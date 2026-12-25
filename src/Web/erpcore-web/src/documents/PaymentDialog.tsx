import { useEffect, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { message, type MessageKey } from '../i18n/locale'
import { normalizeDecimal } from '../metadata/fields'
import type { ActionKeys } from '../sales/actionKeys'
import { createPayment, getReceivable, type PaymentInput, type Receivable } from '../sales/payments'
import { DecimalInput } from './DecimalInput'
import { DocumentDialog } from './DocumentDialog'
import { TillField, useTill } from './TillField'
import { showTyped } from './draft'
import { useCompanyToday, useOwnDayOnly } from '../today'
import { useFailureText } from './useFailureText'
import { useLostAnswer } from './useLostAnswer'
import { ProblemText } from '../components/ProblemText'
import { inSentence, type Said } from '../i18n/useProblemTitle'

const NOTHING = /^-?0*(\.0*)?$/
/** Nothing, or less than nothing: the buyer is owed money, and that is not an amount to take. */
const NOT_OWED = /^(-.*|0*(\.0*)?)$/

type Props = {
  invoiceId: string
  /** The invoice's shop: the till starts there. */
  warehouseId?: string | null
  /** The document's keys: a payment repeated after a lost answer must reuse its key, also after the dialog was closed. */
  keys: ActionKeys
  onPaid: () => void
  onClose: () => void
}

/** A payment receipt against the posted invoice; what is still owed is the server's figure. */
export function PaymentDialog({ invoiceId, warehouseId, keys, onPaid, onClose }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useFailureText()
  const lost = useLostAnswer()
  const [receivable, setReceivable] = useState<Receivable | null>(null)
  const [date, setDate] = useState('')
  const ownDay = useOwnDayOnly(useCompanyToday((today) => setDate((typed) => typed || today)))
  const [method, setMethod] = useState<PaymentInput['method']>('cash')
  const till = useTill(warehouseId, method)
  const [amount, setAmount] = useState('')
  const [error, setError] = useState<Said | null>(null)
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    const abort = new AbortController()
    getReceivable(invoiceId, abort.signal).then(
      (next) => {
        if (abort.signal.aborted) return
        setReceivable(next)
        // Offered, not imposed: an amount already typed stays.
        if (!NOT_OWED.test(next.outstanding)) setAmount((typed) => typed || next.outstanding)
      },
      (cause: unknown) => {
        if (!abort.signal.aborted) setError(reason(cause))
      },
    )
    return () => abort.abort()
    // The failure text reads the locale; a language change must not ask again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [invoiceId])

  function changeMethod(next: PaymentInput['method']) {
    setMethod(next)
    till.clearRefusal()
  }

  async function save(event: FormEvent) {
    event.preventDefault()
    // The money is on its way: a second Enter must not send it again.
    if (busy) return
    if (!date || !amount.trim()) {
      setError({ text: intl.formatMessage(message('payment.incomplete')) })
      return
    }
    const input: PaymentInput = {
      invoiceId,
      paymentDate: date,
      method,
      amount: normalizeDecimal(amount.trim()),
      ...(till.warehouseId && { warehouseId: till.warehouseId }),
    }
    setError(null)
    till.clearRefusal()
    setBusy(true)
    try {
      await keys.run(`pay:${JSON.stringify(input)}`, (key) => createPayment(input, key))
      onPaid()
    } catch (cause) {
      const unknown = lost(cause, 'lost.checkList')
      if (unknown) {
        setError(unknown)
        // What was paid may have changed. Figures that cannot be read again are not shown as if they were true.
        const next = await getReceivable(invoiceId).catch(() => null)
        setReceivable(next)
        if (next) setError(lost(cause, 'lost.checkFigures'))
      } else if (!(await till.refused(cause))) {
        setError(inSentence(reason(cause), (said) => intl.formatMessage(message('payment.failed'), { reason: said })))
      }
      setBusy(false)
    }
  }

  const money = (value: string) => (receivable ? <MoneyText amount={value} currency={receivable.currency} /> : null)
  const label = (key: MessageKey) => intl.formatMessage(message(key))

  return (
    <DocumentDialog title={label('payment.title')} onClose={onClose}>
      <form onSubmit={(event) => void save(event)}>
        {receivable && (
          <dl className="dialog-summary">
            {receivable.gross !== undefined && (
              <div>
                <dt>{label('structure.gross')}</dt>
                <dd>{money(receivable.gross)}</dd>
              </div>
            )}
            {receivable.credited !== undefined && !NOTHING.test(receivable.credited) && (
              <div>
                <dt>{label('structure.credited')}</dt>
                <dd>{money(receivable.credited)}</dd>
              </div>
            )}
            {receivable.paid !== undefined && (
              <div>
                <dt>{label('structure.paid')}</dt>
                <dd>{money(receivable.paid)}</dd>
              </div>
            )}
            <div className="dialog-summary-total">
              <dt>{label('structure.outstanding')}</dt>
              <dd>{money(receivable.outstanding)}</dd>
            </div>
          </dl>
        )}
        <div className="dialog-fields">
          <label>
            {label('payment.date')}
            <input type="date" {...ownDay} value={date} onChange={(event) => setDate(event.target.value)} />
          </label>
          <label>
            {label('payment.method')}
            <select value={method} onChange={(event) => changeMethod(event.target.value as PaymentInput['method'])}>
              <option value="cash">{label('journal.method.cash')}</option>
              <option value="card">{label('journal.method.card')}</option>
              <option value="bank">{label('journal.method.bank')}</option>
            </select>
          </label>
          <TillField till={till} />
          <label>
            {label('payment.amount')}
            <DecimalInput
              label={label('payment.amount')}
              value={amount}
              show={(wire) => showTyped(wire, format)}
              onChange={setAmount}
            />
          </label>
        </div>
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
            {label('form.action.save')}
            <kbd aria-hidden="true">Enter</kbd>
          </button>
          <button type="button" className="journal-button" onClick={onClose}>
            {label('journal.confirm.cancel')}
            <kbd aria-hidden="true">Esc</kbd>
          </button>
        </div>
      </form>
    </DocumentDialog>
  )
}
