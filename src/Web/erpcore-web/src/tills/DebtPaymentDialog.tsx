import { useEffect, useId, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { isLimited } from '../auth/session'
import { ProblemText } from '../components/ProblemText'
import { usePhone } from '../components/usePhone'
import { CashChange } from '../documents/CashChange'
import { DecimalInput } from '../documents/DecimalInput'
import { DocumentDialog } from '../documents/DocumentDialog'
import { showTyped } from '../documents/draft'
import { isAbove, isNotPositive } from '../documents/money'
import { TillField, useTill } from '../documents/TillField'
import { useFailureText } from '../documents/useFailureText'
import { useLostAnswer } from '../documents/useLostAnswer'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { addDecimals } from '../journal/decimal'
import { ProblemError } from '../metadata/api'
import { amountWire } from '../components/amountMark'
import type { ActionKeys } from '../sales/actionKeys'
import type { PaymentMethod } from '../sales/payments'
import { useCompanyToday } from '../today'
import { payCustomerDebt, readCustomerDebt, spread, type CustomerDebt, type CustomerPayment } from './customerDebt'
import { opposite } from './TillAfter'
import { missingMoney } from '../documents/missingMoney'

const AMOUNT = /^\d+(\.\d{1,2})?$/

/**
 * Takes money against all a customer owes: the server splits it oldest first and dates it today. A part that is not taken here
 * (another shop's, or of no shop) is said as one sum.
 */
export function DebtPaymentDialog({
  customerId,
  keys,
  onPaid,
  onClose,
}: {
  customerId: string
  /** The card's keys: a take repeated after a lost answer reuses its key, also after the window was closed. */
  keys: ActionKeys
  onPaid: (payment: CustomerPayment) => void
  onClose: () => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useFailureText()
  const lost = useLostAnswer()
  const { user } = useAuth()
  const overId = useId()
  const today = useCompanyToday()
  const [debt, setDebt] = useState<CustomerDebt | null>(null)
  const [method, setMethod] = useState<PaymentMethod>('cash')
  const phone = usePhone()
  // "The till last chosen on this phone": the office screen asks every time.
  const till = useTill(null, method, { remember: phone })
  const [amount, setAmount] = useState('')
  const [received, setReceived] = useState('')
  const [error, setError] = useState<Said | null>(null)
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    const abort = new AbortController()
    readCustomerDebt(customerId, abort.signal).then(
      (read) => {
        if (abort.signal.aborted) return
        setDebt(read)
        // Offered, not imposed: an amount already typed stays. The box opens in use, so it is written as this company writes it.
        if (!isNotPositive(read.here)) setAmount((typed) => typed || read.here.replace('.', format.number.decimal))
      },
      (cause: unknown) => {
        if (!abort.signal.aborted) setError(reason(cause))
      },
    )
    return () => abort.abort()
    // The failure text reads the locale; a language change must not ask again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [customerId])

  const label = (key: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(key), values)
  const money = (value: string) => formatMoney(value, debt?.currency ?? '', format)
  const typed = amountWire(amount)
  const valid = AMOUNT.test(typed) && !isNotPositive(typed)
  // Someone else may have taken the whole share: no amount fits, so none is asked for.
  const nothingHere = debt !== null && isNotPositive(debt.here)
  const over = debt !== null && !nothingHere && valid && isAbove(typed, debt.here)
  const elsewhere = debt ? (addDecimals([debt.total, opposite(debt.here)]) ?? '0') : '0'
  const taken = debt ? spread(debt.rows, valid && !over ? typed : '0') : []
  const stays = debt && !nothingHere && valid && !over ? addDecimals([debt.total, opposite(typed)]) : null

  async function save(event: FormEvent) {
    event.preventDefault()
    // The money is on its way: a second Enter must not send it again. Too much is already said under the box.
    if (busy || !debt || nothingHere || over) return
    if (!valid) {
      // No date on this window; a figure that will not do is told why.
      const why = missingMoney(event.currentTarget as HTMLFormElement, true, false)
      setError({ text: label(amount.trim() ? 'refusal.payments.amount_invalid' : why) })
      return
    }
    const input = { method, amount: typed, ...(till.warehouseId && { warehouseId: till.warehouseId }) }
    setError(null)
    till.clearRefusal()
    setBusy(true)
    try {
      onPaid(await keys.run(`debt:${customerId}:${JSON.stringify(input)}`, (key) => payCustomerDebt(customerId, input, key)))
    } catch (cause) {
      const unknown = lost(cause, 'lost.checkList')
      if (unknown) {
        setError(unknown)
        // What was paid may have changed. Figures that cannot be read again are not shown as if they were true.
        const next = await readCustomerDebt(customerId).catch(() => null)
        setDebt(next)
        if (next) setError(lost(cause, 'lost.checkFigures'))
      } else if (!(await till.refused(cause))) {
        // Someone else may have taken money meanwhile: on fresh figures the window itself says how much is left.
        const more = cause instanceof ProblemError && cause.code === 'payments.exceeds_customer_debt'
        const next = more ? await readCustomerDebt(customerId).catch(() => null) : null
        if (next) setDebt(next)
        if (!next || !isAbove(typed, next.here)) {
          setError(inSentence(reason(cause, null, debt.currency), (text) => label('payment.failed', { reason: text })))
        }
      }
      setBusy(false)
    }
  }

  const ownTill = till.tills.length === 1 ? till.tills[0].name : null

  return (
    <DocumentDialog title={label('debt.pay.title')} onClose={onClose}>
      <form onSubmit={(event) => void save(event)}>
        {debt && (
          <dl className="dialog-summary">
            <div>
              <dt>{label('form.field.customer')}</dt>
              <dd className="wraps">{debt.customerName}</dd>
            </div>
            {method !== 'bank' && ownTill && (
              <div>
                <dt>{label('payment.till')}</dt>
                <dd className="wraps">{ownTill}</dd>
              </div>
            )}
            <div>
              <dt>{label('payment.date')}</dt>
              <dd>{today && label('debt.pay.today', { date: formatDate(today, format) })}</dd>
            </div>
            {!isNotPositive(elsewhere) && (
              <>
                <div>
                  <dt>{label('debt.pay.owesInAll')}</dt>
                  <dd>
                    <MoneyText amount={debt.total} currency={debt.currency} />
                  </dd>
                </div>
                <div>
                  <dt>{label('debt.pay.elsewhere')}</dt>
                  <dd>
                    <MoneyText amount={elsewhere} currency={debt.currency} />
                  </dd>
                </div>
              </>
            )}
            <div className="dialog-summary-total">
              <dt>{label('debt.pay.here')}</dt>
              <dd>
                <MoneyText amount={debt.here} currency={debt.currency} />
              </dd>
            </div>
          </dl>
        )}
        <div className="dialog-fields">
          <label>
            {label('payment.method')}
            <select
              value={method}
              onChange={(event) => {
                setMethod(event.target.value as PaymentMethod)
                till.clearRefusal()
              }}
            >
              <option value="cash">{label('journal.method.cash')}</option>
              <option value="card">{label('journal.method.card')}</option>
              {/* A bank transfer has no till: a member limited to shops could never see it again. */}
              {!isLimited(user) && <option value="bank">{label('journal.method.bank')}</option>}
            </select>
          </label>
          {till.tills.length > 1 && <TillField till={till} />}
          {phone && till.tills.length > 1 && till.fromMemory && <p className="muted">{label('dayTotal.lastTill')}</p>}
          {debt && !nothingHere && (
            <label>
              {label('payment.amount')}
              <DecimalInput
                money
                autoFocus
                label={label('payment.amount')}
                value={amount}
                invalid={over}
                describedBy={over ? overId : undefined}
                show={(wire) => showTyped(wire, format)}
                onChange={(next) => {
                  setAmount(next)
                  setError(null)
                }}
              />
            </label>
          )}
          {nothingHere && (
            <p role="alert" className="field-error">
              {label(isNotPositive(elsewhere) ? 'debt.pay.nothingHere' : 'debt.pay.nothingHere.elsewhere', {
                customer: debt.customerName,
                elsewhere: money(elsewhere),
              })}
            </p>
          )}
          {over && (
            <p id={overId} role="alert" className="field-error">
              {label(isNotPositive(elsewhere) ? 'debt.pay.tooMuch' : 'debt.pay.tooMuch.elsewhere', {
                here: money(debt.here),
                typed: money(typed),
                elsewhere: money(elsewhere),
              })}
            </p>
          )}
          {method === 'cash' && debt && !nothingHere && !over && (
            <CashChange amount={typed} currency={debt.currency} received={received} onReceived={setReceived} />
          )}
        </div>
        {debt && debt.rows.length > 0 && (
          <div className="debt-pay-rows">
            <table className="debt-pay-table">
              <thead>
                <tr>
                  <th>{label('debt.pay.document')}</th>
                  <th className="amount">{label('opening.debt.left')}</th>
                  <th className="amount">{label('debt.pay.taken')}</th>
                </tr>
              </thead>
              <tbody>
                {debt.rows.map((row, index) => {
                  const part = taken[index]
                  return (
                    <tr key={row.id}>
                      <td>
                        {row.kind === 'opening_debt' ? label('journal.oldDebt', { number: row.number }) : row.number}
                        <span className="muted">{formatDate(row.date, format)}</span>
                      </td>
                      <td className="amount">
                        <MoneyText amount={row.remaining} currency={debt.currency} />
                      </td>
                      <td className="amount">{part ? <MoneyText amount={part} currency={debt.currency} /> : '—'}</td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        )}
        {stays !== null && <p className="dialog-note under">{label('debt.pay.note', { amount: money(stays) })}</p>}
        {error && (
          <p role="alert" className="error">
            <ProblemText said={error} />
          </p>
        )}
        <div className="modal-actions">
          <span className="dialog-hint">
            <kbd>Tab</kbd> {label('dialog.tabHint')}
          </span>
          <button type="submit" className="journal-button primary" disabled={busy || !debt || nothingHere}>
            {/* A phone has one button under the thumb: it says the sum it takes. */}
            {phone && !nothingHere && valid && !over && debt ? `${label('debt.pay.title')}: ${money(typed)}` : label('debt.pay.title')}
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
