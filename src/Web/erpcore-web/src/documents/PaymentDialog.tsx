import { useEffect, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { ProblemError } from '../metadata/api'
import { normalizeDecimal } from '../metadata/fields'
import type { ActionKeys } from '../sales/actionKeys'
import { createPayment, getReceivable, type PaymentInput, type PaymentMethod, type PaymentTarget } from '../sales/payments'
import { readOpeningDebts, type OpeningDebt } from '../tills/api'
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

/** A posted invoice, or a debt from before ErpCore: the window pays one of them. */
type Paid = { invoiceId: string; debt?: never } | { debt: OpeningDebt; invoiceId?: never }

type Props = Paid & {
  /** The invoice's shop: the till starts there. An old debt has none. */
  warehouseId?: string | null
  /** The screen's keys: a payment repeated after a lost answer must reuse its key, also after the dialog was closed. */
  keys: ActionKeys
  onPaid: () => void
  onClose: () => void
}

/** What is still owed, as the server has it now, and the figures that lead to it. */
type Owed = { currency: string; outstanding: string; figures: { label: MessageKey; amount: string }[] }

/** Null for a debt that is no longer listed. */
async function readOwed(target: PaymentTarget, customerId: string, signal?: AbortSignal): Promise<Owed | null> {
  if ('openingDebtId' in target) {
    const { rows } = await readOpeningDebts(signal, customerId)
    const debt = rows.find((row) => row.id === target.openingDebtId)
    if (!debt) return null
    return {
      currency: debt.currency,
      outstanding: debt.remaining,
      figures: [
        { label: 'opening.debt.debt', amount: debt.amount },
        { label: 'opening.debt.paid', amount: debt.paid },
      ],
    }
  }
  const { currency, outstanding, gross, credited, paid } = await getReceivable(target.invoiceId, signal)
  const figures: Owed['figures'] = []
  if (gross !== undefined) figures.push({ label: 'structure.gross', amount: gross })
  if (credited !== undefined && !NOTHING.test(credited)) figures.push({ label: 'structure.credited', amount: credited })
  if (paid !== undefined) figures.push({ label: 'structure.paid', amount: paid })
  return { currency, outstanding, figures }
}

/** A payment receipt against a posted invoice or an old debt; what is still owed is the server's figure. */
export function PaymentDialog({ invoiceId, debt, warehouseId, keys, onPaid, onClose }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useFailureText()
  const lost = useLostAnswer()
  const [owed, setOwed] = useState<Owed | null>(null)
  const target: PaymentTarget = debt ? { openingDebtId: debt.id } : { invoiceId }
  const read = (signal?: AbortSignal) => readOwed(target, debt?.customerId ?? '', signal)
  const [date, setDate] = useState('')
  const ownDay = useOwnDayOnly(useCompanyToday((today) => setDate((typed) => typed || today)))
  const [method, setMethod] = useState<PaymentMethod>('cash')
  const till = useTill(warehouseId, method)
  const [amount, setAmount] = useState('')
  const [error, setError] = useState<Said | null>(null)
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    const abort = new AbortController()
    read(abort.signal).then(
      (next) => {
        if (abort.signal.aborted) return
        if (!next) {
          setError({ text: intl.formatMessage(message('refusal.payments.opening_debt_not_found')) })
          return
        }
        setOwed(next)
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
  }, [invoiceId, debt?.id])

  function changeMethod(next: PaymentMethod) {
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
      ...target,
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
        const next = await read().catch(() => null)
        setOwed(next)
        if (next) setError(lost(cause, 'lost.checkFigures'))
      } else if (!(await till.refused(cause))) {
        // The app's sentence for this code names an invoice.
        const more = debt && cause instanceof ProblemError && cause.code === 'payments.exceeds_outstanding'
        const refusal = more ? { ...reason(cause), text: label('payment.debt.exceeds') } : reason(cause)
        setError(inSentence(refusal, (said) => intl.formatMessage(message('payment.failed'), { reason: said })))
        // Someone else took money on it meanwhile: the figures on screen are old.
        if (more) await read().then((next) => next && setOwed(next), () => undefined)
      }
      setBusy(false)
    }
  }

  const label = (key: MessageKey) => intl.formatMessage(message(key))

  return (
    <DocumentDialog title={label('payment.title')} onClose={onClose}>
      <form onSubmit={(event) => void save(event)}>
        {owed && (
          <dl className="dialog-summary">
            {debt && (
              <>
                <div>
                  <dt>{label('form.field.customer')}</dt>
                  <dd>{debt.customerName}</dd>
                </div>
                <div>
                  <dt>{label('opening.debt.oldDocument')}</dt>
                  <dd>
                    {debt.number} · {formatDate(debt.documentDate, format)}
                  </dd>
                </div>
              </>
            )}
            {owed.figures.map((figure) => (
              <div key={figure.label}>
                <dt>{label(figure.label)}</dt>
                <dd>
                  <MoneyText amount={figure.amount} currency={owed.currency} />
                </dd>
              </div>
            ))}
            <div className="dialog-summary-total">
              <dt>{label('structure.outstanding')}</dt>
              <dd>
                <MoneyText amount={owed.outstanding} currency={owed.currency} />
              </dd>
            </div>
          </dl>
        )}
        <div className="dialog-fields">
          <label>
            {label('payment.date')}
            <input type="date" min={debt?.entryDate} {...ownDay} value={date} onChange={(event) => setDate(event.target.value)} />
          </label>
          <label>
            {label('payment.method')}
            <select value={method} onChange={(event) => changeMethod(event.target.value as PaymentMethod)}>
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
