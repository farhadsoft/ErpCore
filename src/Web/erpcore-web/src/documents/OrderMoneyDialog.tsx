import { useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { ProblemText } from '../components/ProblemText'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { priceLines, ProblemError } from '../metadata/api'
import { amountWire } from '../components/amountMark'
import type { ActionKeys } from '../sales/actionKeys'
import { getAdvances, giveBackAdvance, takeAdvance, type OrderAdvances } from '../sales/advances'
import type { PaymentMethod } from '../sales/payments'
import { useCompanyToday } from '../today'
import { cashAboveTaken } from './cashAboveTaken'
import { DecimalInput } from './DecimalInput'
import { DocumentDialog } from './DocumentDialog'
import { showTyped } from './draft'
import { TillField, useTill } from './TillField'
import { useFailureText } from './useFailureText'
import { useLostAnswer } from './useLostAnswer'
import { isAbove, isNotPositive } from './money'

/** The refusals that say the amount is too high, and which figure is the most. */
const ON_AMOUNT: Record<string, 'canTake' | 'held'> = {
  'payments.advance_above_open': 'canTake',
  'payments.exceeds_held': 'held',
}

type Props = {
  /** Take money on the order, or give some of the held money back. */
  kind: 'take' | 'back'
  orderId: string
  /** The order's shop: the till starts there. */
  warehouseId: string | null
  /** The order's number, for a refusal to name it. */
  number?: string | null
  money: OrderAdvances
  /** The order's total as the server previews it; null when there is no preview. */
  total: string | null
  /** The document's keys: money sent again after a lost answer must reuse its key, also after the dialog was closed. */
  keys: ActionKeys
  /** The order's figures may have moved: the form reads them again. */
  onReread: () => void
  onSaved: () => void
  onClose: () => void
}

/** Money taken on a customer order, or given back from it. The server dates both today and decides what may be taken. */
export function OrderMoneyDialog({ kind, orderId, warehouseId, number, money, total, keys, onReread, onSaved, onClose }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useFailureText()
  const lost = useLostAnswer()
  const today = useCompanyToday()
  // Null once they could not be read again: old figures are not shown as if they were true.
  const [figures, setFigures] = useState<OrderAdvances | null>(money)
  const [method, setMethod] = useState<PaymentMethod>('cash')
  const till = useTill(warehouseId, method)
  const [amount, setAmount] = useState('')
  const [why, setWhy] = useState('')
  const [error, setError] = useState<Said | null>(null)
  /** `told`: the sentence carries the figure itself. */
  const [tooMuch, setTooMuch] = useState<{ said: Said; most: 'canTake' | 'held'; told?: boolean } | null>(null)
  const [busy, setBusy] = useState(false)
  const back = kind === 'back'
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const failed: MessageKey = back ? 'refund.failed' : 'payment.failed'

  async function reread() {
    const next = await getAdvances(orderId).catch(() => null)
    setFigures(next)
    onReread()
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
    if (!amount.trim()) return setError({ text: label('order.money.incomplete') })
    if (back && !why.trim()) return setError({ text: label('refusal.payments.reason_invalid') })
    const input = {
      method,
      amount: amountWire(amount),
      ...(till.warehouseId && { warehouseId: till.warehouseId }),
    }
    const action = `advance-${kind}:${orderId}:${JSON.stringify(input)}:${back ? why.trim() : ''}`
    setError(null)
    till.clearRefusal()
    setBusy(true)
    try {
      await keys.run(action, (key) =>
        back ? giveBackAdvance(orderId, { ...input, reason: why.trim() }, key) : takeAdvance(orderId, input, key),
      )
      onSaved()
    } catch (cause) {
      await refused(cause, input.amount)
      setBusy(false)
    }
  }

  async function refused(cause: unknown, typed: string) {
    const unknown = lost(cause, 'lost.checkList')
    if (unknown) {
      setError(unknown)
      if (await reread()) setError(lost(cause, 'lost.checkFigures'))
      return
    }
    if (await till.refused(cause)) return
    const problem = cause instanceof ProblemError ? cause : null
    const most = ON_AMOUNT[problem?.code ?? '']
    if (most) {
      const said = reason(cause)
      setTooMuch({ said, most })
      const next = await reread()
      // Named and counted from what this window reads: the server sends no sum here.
      if (number && next && isAbove(typed, next[most])) {
        const sum = (value: string) => formatMoney(value, next.currency, format)
        // With nothing left no smaller sum would do, so the sentence does not ask for one.
        const none = isNotPositive(next[most])
        const key: MessageKey =
          most === 'held'
            ? none ? 'moneyRefusal.orderHeldNone' : 'moneyRefusal.orderHeld'
            : none ? 'moneyRefusal.orderCanTakeNone' : 'moneyRefusal.orderCanTake'
        const text = intl.formatMessage(message(key), { number, most: sum(next[most]), typed: sum(typed) })
        // Not over a field that was typed in meanwhile.
        setTooMuch((current) => current && { most, told: true, said: { ...said, text } })
      }
      return
    }
    // More cash than was taken in cash: the sentence carries the most itself, at the amount.
    if (problem?.code === 'payments.cash_above_taken') {
      const said = reason(cause)
      const text = number ? cashAboveTaken(intl, format, problem, number, typed, money.currency) : said.text
      return setTooMuch({ said: { ...said, text }, most: 'held', told: true })
    }
    // The price rule refuses only the first money, and here the way on is another person, not another price.
    const low = problem?.price?.code === 'sales.price_below_minimum' ? problem.price : null
    const said = priceLines(cause)
      ? { ...reason(cause), text: label('order.money.belowFloor.several') }
      : low
      ? {
          ...reason(cause),
          text: intl.formatMessage(message('order.money.belowFloor'), {
            productName: low.productName,
            lowestPrice: showTyped(low.lowestPrice, format),
          }),
        }
      : reason(cause)
    // The catalog's sentence for this code is about posting an invoice; here it is money taken on the order.
    const worded =
      problem?.code === 'sales.order_advance_other_shop' ? { ...said, text: label('retail.order.otherShopMoney') } : said
    setError(inSentence(worded, (text) => intl.formatMessage(message(failed), { reason: text })))
  }

  const figure = (value: string) => (figures ? <MoneyText amount={value} currency={figures.currency} /> : null)

  const methodField = (
    <label>
      {label('payment.method')}
      <select value={method} onChange={(event) => change(() => {
        setMethod(event.target.value as PaymentMethod)
        till.clearRefusal()
      })}>
        <option value="cash">{label('journal.method.cash')}</option>
        <option value="card">{label('journal.method.card')}</option>
        <option value="bank">{label('journal.method.bank')}</option>
      </select>
    </label>
  )
  const dateField = (
    <label>
      {label('payment.date')}
      <input type="date" readOnly value={today} />
    </label>
  )

  return (
    <DocumentDialog title={label(back ? 'refund.title' : 'payment.title')} onClose={onClose}>
      <form noValidate onSubmit={(event) => void save(event)}>
        {figures && (
          <dl className="dialog-summary">
            {total !== null && (
              <div>
                <dt>{label('order.money.total')}</dt>
                <dd>{figure(total)}</dd>
              </div>
            )}
            <div className={back ? 'dialog-summary-total' : undefined}>
              <dt>{label('order.money.held')}</dt>
              <dd>{figure(figures.held)}</dd>
            </div>
            {!back && (
              <div className="dialog-summary-total">
                <dt>{label('order.money.canTake')}</dt>
                <dd>{figure(figures.canTake)}</dd>
              </div>
            )}
          </dl>
        )}
        <div className="dialog-fields">
          {!back && dateField}
          {methodField}
          <TillField till={till} />
          {back && dateField}
          <label>
            {label('payment.amount')}
            <DecimalInput
              money
              label={label('payment.amount')}
              value={amount}
              invalid={tooMuch !== null}
              describedBy={tooMuch ? 'order-money-most' : undefined}
              show={(wire) => showTyped(wire, format)}
              onChange={(next) => change(() => setAmount(next))}
            />
          </label>
          {tooMuch && (
            <div id="order-money-most" role="alert" className="field-refusal">
              <p className="field-error">
                <ProblemText said={tooMuch.said} />
              </p>
              {figures && !tooMuch.told && (
                <p className="dialog-note">
                  {intl.formatMessage(message('refund.atMost'), {
                    amount: <MoneyText amount={figures[tooMuch.most]} currency={figures.currency} />,
                  })}
                </p>
              )}
            </div>
          )}
          {back && (
            <label>
              {label('journal.reverse.reason')}
              <input type="text" autoComplete="off" maxLength={500} value={why} onChange={(event) => change(() => setWhy(event.target.value))} />
            </label>
          )}
        </div>
        <p className="dialog-note under">{label(back ? 'order.money.backNote' : 'order.money.todayNote')}</p>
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
            {label(back ? 'refund.title' : 'form.action.save')}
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
