import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { ProblemText } from '../components/ProblemText'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { amountWire } from '../components/amountMark'
import { ProblemError } from '../metadata/api'
import type { ActionKeys } from '../sales/actionKeys'
import { createRefund, getReceivable, type PaymentMethod, type Receivable, type RefundInput } from '../sales/payments'
import { useCompanyToday, useOwnDayOnly } from '../today'
import { DecimalInput } from './DecimalInput'
import { DocumentDialog } from './DocumentDialog'
import { showTyped } from './draft'
import { TillField, useTill } from './TillField'
import { useFailureText } from './useFailureText'
import { useLostAnswer } from './useLostAnswer'
import { cashAboveTaken } from './cashAboveTaken'
import { isAbove, isNotPositive } from './money'
import { missingMoney } from './missingMoney'
import { refundMethod } from './refundMethod'

const NOTHING = /^-?0*(\.0*)?$/

/** What the server says can still be given back to an overpaid buyer; empty when there is nothing. */
function toGive({ outstanding, refundable }: Receivable): string {
  if (!outstanding?.startsWith('-') || NOTHING.test(outstanding)) return ''
  const sum = refundable ?? outstanding.slice(1)
  return isNotPositive(sum) ? '' : sum
}

/** Where a refusal is said: under the field it is about, with the figure that bounds it, or at the foot of the window. */
const AMOUNT_REFUSALS = ['payments.exceeds_overpaid', 'payments.cash_above_taken', 'payments.amount_invalid', 'payments.amount_format']
const DATE_REFUSALS = [
  'payments.date_invalid',
  'payments.refund_date_future',
  'payments.refund_date_early',
  'identity.period_closed',
]
/** Refusals that say the figures on screen are old. */
const STALE = ['payments.exceeds_overpaid', 'payments.refund_date_early', 'payments.refund_later_document']

/** `lost`: no answer came, so the money may have been given back. */
type Refused = { at: 'amount' | 'date' | 'window'; code: string; said: Said; lost?: true; /** The sentence carries the figure itself. */ told?: boolean }

type Props = {
  invoiceId: string
  /** The invoice's shop: the till starts there. */
  warehouseId?: string | null
  /** The invoice's number, for a refusal to name it. */
  number?: string | null
  /** The order the invoice was made from: its advance is money the invoice was paid with. */
  orderId?: string | null
  /** The document's keys: a refund repeated after a lost answer must reuse its key, also after the dialog was closed. */
  keys: ActionKeys
  onRefunded: () => void
  onClose: () => void
}

/** Money given back to the buyer of a posted invoice; what may be given back is the server's figure. */
export function RefundDialog({ invoiceId, warehouseId, number, orderId = null, keys, onRefunded, onClose }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useFailureText()
  const lost = useLostAnswer()
  const today = useCompanyToday()
  const ownDay = useOwnDayOnly(today)
  const form = useRef<HTMLFormElement>(null)
  const [receivable, setReceivable] = useState<Receivable | null>(null)
  const [method, setMethod] = useState<PaymentMethod>('cash')
  // A way chosen by hand is not moved by what is read afterwards.
  const chosen = useRef(false)
  const [typedDate, setDate] = useState<string | null>(null)
  const till = useTill(warehouseId, method)
  const [amount, setAmount] = useState('')
  const [refused, setRefused] = useState<Refused | null>(null)
  const [busy, setBusy] = useState(false)

  // Cash leaves the till today and the server writes the date itself; card and bank money can be dated.
  const cash = method === 'cash'
  const date = cash ? today : (typedDate ?? today)
  const latest = receivable?.latestDocumentDate ?? null
  // Nothing can be given back before a document that is dated later than today.
  const blocked = latest !== null && today !== '' && latest > today

  useEffect(() => {
    const abort = new AbortController()
    // The window starts on the way the sale was paid (ERPCO-1022), set with the figures so Enter never meets the wrong one.
    const read = getReceivable(invoiceId, abort.signal).then(async (next) => ({
      next,
      paidBy: await refundMethod(invoiceId, orderId, toGive(next), abort.signal),
    }))
    read.then(
      ({ next, paidBy }) => {
        if (abort.signal.aborted) return
        if (!chosen.current) setMethod(paidBy)
        setReceivable(next)
        // The sum to give back is there already (ERPCO-804); what was typed meanwhile stays.
        setAmount((typed) => typed || toGive(next))
      },
      (cause: unknown) => {
        if (!abort.signal.aborted) setRefused({ at: 'window', code: '', said: reason(cause) })
      },
    )
    return () => abort.abort()
    // The failure text reads the locale; a language change must not ask again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [invoiceId, orderId])

  useEffect(() => {
    form.current?.querySelector<HTMLElement>('input[aria-invalid="true"]')?.focus()
  }, [refused])

  // Once the sum has arrived, Enter gives it back (ERPCO-804): the cursor goes from the window itself to the button.
  const placed = useRef(false)
  useEffect(() => {
    if (!receivable || placed.current || !form.current) return
    placed.current = true
    // Someone who has gone to a field meanwhile keeps their place.
    if (!toGive(receivable) || !document.activeElement?.contains(form.current)) return
    form.current.querySelector<HTMLElement>('button[type="submit"]:not(:disabled)')?.focus()
  }, [receivable])

  function changeMethod(next: PaymentMethod) {
    chosen.current = true
    setMethod(next)
    // That the money may already be recorded stays true whatever is changed.
    setRefused((current) => (current?.lost ? current : null))
    till.clearRefusal()
  }

  async function save(event: FormEvent) {
    event.preventDefault()
    // The money is on its way: a second Enter must not send it again.
    if (busy || blocked) return
    if (!amount.trim() || (!cash && !date)) {
      const why = missingMoney(form.current, !amount.trim(), !cash && !date)
      setRefused({ at: 'window', code: '', said: { text: label(why) } })
      return
    }
    const input: RefundInput = {
      invoiceId,
      method,
      amount: amountWire(amount),
      ...(!cash && { refundDate: date }),
      ...(till.warehouseId && { warehouseId: till.warehouseId }),
    }
    setRefused(null)
    till.clearRefusal()
    setBusy(true)
    try {
      await keys.run(`refund:${JSON.stringify(input)}`, (key) => createRefund(input, key))
      onRefunded()
    } catch (cause) {
      if (!(await till.refused(cause))) await show(cause, input.amount)
      setBusy(false)
    }
  }

  async function show(cause: unknown, typed: string) {
    const unknown = lost(cause, 'lost.checkList')
    if (unknown) {
      setRefused({ at: 'window', code: '', said: unknown, lost: true })
      // What was given back may have changed. Figures that cannot be read again are not shown as if they were true.
      const next = await getReceivable(invoiceId).catch(() => null)
      setReceivable(next)
      if (next) setRefused({ at: 'window', code: '', said: lost(cause, 'lost.checkFigures') ?? unknown, lost: true })
      return
    }
    const code = (cause instanceof ProblemError && cause.code) || ''
    const at = AMOUNT_REFUSALS.includes(code) ? 'amount' : DATE_REFUSALS.includes(code) ? 'date' : 'window'
    // Someone else moved the money or a document since the window was opened. If it cannot be read, the old figures stay.
    const next = STALE.includes(code) ? await getReceivable(invoiceId).catch(() => null) : null
    if (next) setReceivable(next)
    const cashLeft =
      code === 'payments.cash_above_taken' && cause instanceof ProblemError && number && receivable
        ? cashAboveTaken(intl, format, cause, number, typed, receivable.currency)
        : null
    const above = code === 'payments.exceeds_overpaid' ? tooMuch(typed, next) : cashLeft
    const said = above ? { ...reason(cause), text: above } : reason(cause)
    setRefused({
      at,
      code,
      told: above !== null,
      said:
        at === 'window' && code !== 'payments.refund_later_document'
          ? inSentence(said, (text) => intl.formatMessage(message('refund.failed'), { reason: text }))
          : said,
    })
  }

  /** Which invoice may give back how much, and what was typed; null when that cannot be said truthfully. */
  function tooMuch(typed: string, now: Receivable | null): string | null {
    if (!number || now?.refundable === undefined) return null
    if (isNotPositive(now.refundable)) return intl.formatMessage(message('moneyRefusal.nothingToRefund'), { number })
    if (!isAbove(typed, now.refundable)) return null
    const sum = (value: string) => formatMoney(value, now.currency, format)
    return intl.formatMessage(message('moneyRefusal.overRefundable'), { number, most: sum(now.refundable), typed: sum(typed) })
  }

  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const money = (value: string) => (receivable ? <MoneyText amount={value} currency={receivable.currency} /> : null)
  const owed = receivable?.outstanding.startsWith('-') && !NOTHING.test(receivable.outstanding)

  /** The figure that says how far the refused field may go. */
  function bound(): string | null {
    if (!refused || !receivable || refused.told) return null
    if (refused.code === 'payments.exceeds_overpaid' && receivable.refundable !== undefined) {
      return intl.formatMessage(message('refund.atMost'), {
        amount: formatMoney(receivable.refundable, receivable.currency, format),
      })
    }
    if (refused.code === 'payments.refund_date_early' && latest) {
      return intl.formatMessage(message('refund.earliestDate'), { date: formatDate(latest, format) })
    }
    return null
  }

  const refusalAt = (field: 'amount' | 'date') =>
    refused?.at === field && (
      <div className="field-refusal" id={`refund-${field}-refusal`}>
        <p role="alert" className="field-error">
          <ProblemText said={refused.said} />
        </p>
        {bound() && <p>{bound()}</p>}
      </div>
    )

  const atFoot = refused?.at === 'window' ? refused : null

  return (
    <DocumentDialog title={label('refund.title')} onClose={onClose}>
      <form ref={form} onSubmit={(event) => void save(event)}>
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
              <dt>{label(owed ? 'refund.owed' : 'structure.outstanding')}</dt>
              <dd>{money(owed ? receivable.outstanding.slice(1) : receivable.outstanding)}</dd>
            </div>
          </dl>
        )}
        <div className="dialog-fields">
          <label>
            {label('payment.method')}
            <select value={method} disabled={blocked} onChange={(event) => changeMethod(event.target.value as PaymentMethod)}>
              <option value="cash">{label('journal.method.cash')}</option>
              <option value="card">{label('journal.method.card')}</option>
              <option value="bank">{label('journal.method.bank')}</option>
            </select>
          </label>
          <TillField till={till} />
          <label>
            {label('payment.date')}
            <input
              type="date"
              {...ownDay}
              value={date}
              readOnly={cash}
              aria-invalid={refused?.at === 'date' || undefined}
              aria-describedby={refused?.at === 'date' ? 'refund-date-refusal' : undefined}
              onChange={(event) => setDate(event.target.value)}
            />
          </label>
          {refusalAt('date')}
          <label>
            {label('payment.amount')}
            <DecimalInput
              money
              label={label('payment.amount')}
              value={amount}
              invalid={refused?.at === 'amount'}
              describedBy={refused?.at === 'amount' ? 'refund-amount-refusal' : undefined}
              show={(wire) => showTyped(wire, format)}
              onChange={setAmount}
            />
          </label>
          {refusalAt('amount')}
        </div>
        {blocked ? (
          <>
            <p role="alert" className="error">
              {label('refusal.payments.refund_later_document')}
            </p>
            <p>{intl.formatMessage(message('refund.thatDate'), { date: formatDate(latest, format) })}</p>
          </>
        ) : (
          <>
            {atFoot && (
              <p role="alert" className="error">
                <ProblemText said={atFoot.said} />
              </p>
            )}
            {cash ? (
              <p className="dialog-note under">{label('refund.cashNote')}</p>
            ) : (
              latest && (
                <p className="dialog-note under">
                  {intl.formatMessage(message('refund.dateRange'), { date: formatDate(latest, format) })}
                </p>
              )
            )}
          </>
        )}
        <div className="modal-actions">
          <span className="dialog-hint">
            <kbd>Tab</kbd> {label('dialog.tabHint')}
          </span>
          <button type="submit" className="journal-button" disabled={busy || blocked}>
            {label('refund.title')}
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
