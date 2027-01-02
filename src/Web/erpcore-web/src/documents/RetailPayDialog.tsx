import { useCallback, useEffect, useRef, useState, type KeyboardEvent, type MouseEvent } from 'react'
import { useIntl } from 'react-intl'
import { ProblemText } from '../components/ProblemText'
import { usePhone } from '../components/usePhone'
import { EmployeeSelect } from '../employees/EmployeePicker'
import type { EmployeeChoice } from '../employees/useEmployeeChoice'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { Said } from '../i18n/useProblemTitle'
import { addDecimals } from '../journal/decimal'
import { amountWire, useAmountMark } from '../components/amountMark'
import type { PaymentMethod } from '../sales/payments'
import type { PostPayment } from '../sales/retail'
import { useCompanyToday, useOwnDayOnly } from '../today'
import { missingMoney } from './missingMoney'
import { CashChange, changeBack } from './CashChange'
import { DecimalInput } from './DecimalInput'
import { DocumentDialog } from './DocumentDialog'
import type { Named } from './namedSale'
import { ReferenceSelect, type Pinned } from './ReferenceSelect'
import { priceMoney } from '../catalog/priceText'
import { showTyped } from './draft'
import { above } from './useOrderMoney'
import { ClosedDateNotice } from './ClosedDateNotice'

const ZERO = /^-?0*(\.0*)?$/
/** What the server reads as money: digits, at most two decimals that count. */
const PAYABLE = /^-?\d+(\.\d{1,2}0*)?$/

/**
 * A refusal that is about the money, so the window keeps it; `toPay` is the figure the server holds now, and `total` the new total
 * of a sale that changed as it was saved, which leaves the typed amount alone.
 */
export type PayRefusal = { said: Said; toPay?: string; total?: string }

export type Change = { amount: string; currency: string }

/**
 * The payment taken as a retail invoice is posted (ERPCO-512): the shop's buyer owes nothing, so the whole amount is taken here.
 * Plain Enter does nothing in this window; the button and Ctrl+Enter post.
 */
export function RetailPayDialog({
  customer,
  shop,
  issueDate,
  currency,
  total,
  advance,
  toPay,
  note,
  employee,
  warehouseId,
  naming,
  onPost,
  onClose,
}: {
  customer: string
  /** The shop the money goes to: the document's warehouse. */
  shop: string
  issueDate: string
  currency: string
  total: string
  /** Money held on the order this invoice is made from. */
  advance?: string
  /** What is left to pay; null when the member may not see an order's money. */
  toPay: string | null
  /** What posting does, as the ordinary question says it. */
  note: MessageKey
  employee: EmployeeChoice
  warehouseId: string
  /**
   * Lets a customer be named for a part payment (ERPCO-965): how the customer list is arranged. Absent where the sale keeps its
   * customer. Keep it stable.
   */
  naming?: Pinned
  /**
   * Null once the screen has dealt with the answer. `change` is what the buyer is to get back, when there is some. `named` is the
   * customer chosen here, who then owes the rest.
   */
  onPost: (payment: PostPayment, change?: Change, named?: Named) => Promise<PayRefusal | null>
  onClose: () => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const [date, setDate] = useState('')
  const today = useCompanyToday((answer) => setDate((typed) => typed || answer))
  const ownDay = useOwnDayOnly(today)
  const [method, setMethod] = useState<PaymentMethod>('cash')
  const [due, setDue] = useState(toPay)
  const [amount, setAmount] = useState(toPay ?? total)
  const [received, setReceived] = useState('')
  const [error, setError] = useState<Said | null>(null)
  const [busy, setBusy] = useState(false)
  const [gross, setGross] = useState(total)
  const [chosen, setChosen] = useState<{ id: string; name: string } | null>(null)
  const [choosing, setChoosing] = useState(false)
  // The keys are heard from inside. At a desk the cursor waits in "money received", where plain Enter does nothing; on a phone
  // no field is focused, its keyboard would open. Never a button: Enter on it would post.
  const phone = usePhone()
  const [atDesk] = useState(!phone)
  // The boxes of the window, to put the cursor in the one that is empty.
  const [fields, setFields] = useState<HTMLDivElement | null>(null)
  const takeFocus = useCallback(
    (node: HTMLDivElement | null) => (atDesk ? (node?.querySelector<HTMLElement>('.cash-received input') ?? node) : node)?.focus(),
    [atDesk],
  )

  const typed = amountWire(amount)
  const marked = useAmountMark()(amount) !== null
  const apart = due === null || !typed ? null : addDecimals([typed, `-${due}`])
  const short = apart !== null && !ZERO.test(apart) && apart.startsWith('-')
  // A named customer may owe the rest, but the money taken is more than nothing.
  const mismatch: MessageKey | null =
    chosen && typed && PAYABLE.test(typed) && !above(typed)
      ? 'refusal.payments.amount_invalid'
      : apart === null || ZERO.test(apart)
        ? null
        : !short
          ? 'retail.pay.tooMuch'
          : chosen
            ? null
            : 'retail.pay.tooLittle'
  const owed = chosen && short && !mismatch ? apart!.slice(1) : null
  const held = advance !== undefined && above(advance)

  async function post() {
    // The money is on its way: a second press must not send it again.
    if (busy || mismatch) return
    // No form to hold back here: the box says what is wrong with the amount, and the cursor goes to it.
    if (marked) {
      setError(null)
      fields?.querySelector<HTMLInputElement>('[data-amount-mark]')?.focus()
      return
    }
    if (!date || !typed) {
      setError({ text: label(missingMoney(fields, !typed, !date)) })
      return
    }
    // "1 000" is not a number to the server, which would answer in English (decision 174).
    if (!PAYABLE.test(typed)) {
      setError({ text: intl.formatMessage(message('retail.pay.amountFormat'), { typed: amount.trim() }) })
      return
    }
    setError(null)
    setBusy(true)
    const back = method === 'cash' ? changeBack(received, typed) : null
    const change = back !== null && above(back) ? { amount: back, currency } : undefined
    const money: PostPayment = { method, amount: typed, date }
    const refused = await (chosen ? onPost(money, change, { ...chosen, total: gross }) : onPost(money, change))
    if (!refused) return
    if (refused.total !== undefined) {
      setGross(refused.total)
      setDue(refused.total)
    }
    if (refused.toPay !== undefined) {
      setDue(refused.toPay)
      setAmount(refused.toPay)
    }
    setError(refused.said)
    setBusy(false)
  }

  function onKeyDown(event: KeyboardEvent) {
    if (event.key !== 'Enter' || !(event.ctrlKey || event.metaKey)) return
    event.preventDefault()
    event.stopPropagation()
    if (!event.repeat) void post()
  }

  function choose(event: MouseEvent<HTMLButtonElement>) {
    pane.current = event.currentTarget.closest<HTMLDivElement>('.retail-pay')
    setError(null)
    setChoosing(true)
  }

  // The button that opened the chooser is gone after a choice: the focus goes where the window keeps it, or Ctrl+Enter would
  // not be heard. A frame later, after the chooser has given back what it held.
  const pane = useRef<HTMLDivElement | null>(null)
  useEffect(() => {
    if (choosing || !chosen) return
    const frame = requestAnimationFrame(() => takeFocus(pane.current))
    return () => cancelAnimationFrame(frame)
  }, [choosing, chosen, takeFocus])

  // While the money is on its way the window stays: a refusal it keeps must have somewhere to be said.
  return (
    <>
    <DocumentDialog title={label('payment.title')} onClose={() => (busy ? undefined : onClose())}>
      <div ref={takeFocus} tabIndex={-1} className="retail-pay" onKeyDown={onKeyDown}>
        <ClosedDateNotice date={issueDate} />
        <dl className="dialog-summary">
          <div>
            <dt>{label('form.field.customer')}</dt>
            <dd className="wraps">
              {chosen ? (
                <>
                  <strong>{chosen.name}</strong>{' '}
                  <button type="button" className="link-button" disabled={busy} onClick={choose}>
                    {label('retail.pay.changeCustomer')}
                  </button>
                </>
              ) : (
                customer
              )}
            </dd>
          </div>
          {method !== 'bank' && (
            <div>
              <dt>{label('payment.till')}</dt>
              <dd className="wraps">{shop}</dd>
            </div>
          )}
          <div className={held ? undefined : 'dialog-summary-total'}>
            <dt>{label('structure.gross')}</dt>
            <dd>
              <MoneyText amount={gross} currency={currency} />
            </dd>
          </div>
          {held && (
            <>
              <div>
                <dt>{label('order.money.fromHeld')}</dt>
                <dd>
                  <MoneyText amount={`-${advance}`} currency={currency} />
                </dd>
              </div>
              {due !== null && (
                <div className="dialog-summary-total">
                  <dt>{label('order.money.toPay')}</dt>
                  <dd>
                    <MoneyText amount={due} currency={currency} />
                  </dd>
                </div>
              )}
            </>
          )}
        </dl>
        <div className="dialog-fields" ref={setFields}>
          <label>
            {label('payment.date')}
            <input
              type="date"
              min={issueDate}
              max={today || undefined}
              {...ownDay}
              value={date}
              onChange={(event) => setDate(event.target.value)}
            />
          </label>
          <label>
            {label('payment.method')}
            <select value={method} onChange={(event) => setMethod(event.target.value as PaymentMethod)}>
              <option value="cash">{label('journal.method.cash')}</option>
              <option value="card">{label('journal.method.card')}</option>
              <option value="bank">{label('journal.method.bank')}</option>
            </select>
          </label>
          <label>
            {label('payment.amount')}
            <DecimalInput
              money
              label={label('payment.amount')}
              value={amount}
              invalid={mismatch !== null}
              describedBy={mismatch ? 'retail-pay-mismatch' : undefined}
              show={(wire) => showTyped(wire, format)}
              onChange={(next) => {
                setAmount(next)
                setError(null)
              }}
            />
          </label>
          {mismatch && (
            <p id="retail-pay-mismatch" role="alert" className="field-error">
              {intl.formatMessage(message(mismatch), {
                typed: priceMoney(typed ?? '', currency, format),
                due: formatMoney(due ?? '', currency, format),
              })}
            </p>
          )}
          {naming && mismatch === 'retail.pay.tooLittle' && (
            <button type="button" className="journal-button retail-pay-choose" disabled={busy} onClick={choose}>
              {label('retail.pay.chooseCustomer')}
            </button>
          )}
          {method === 'cash' && (
            <CashChange amount={typed} currency={currency} received={received} onReceived={setReceived} />
          )}
          <EmployeeSelect choice={employee} warehouseId={warehouseId} label="retail.pay.takenBy" />
        </div>
        {owed && chosen && (
          <p role="status" className="retail-pay-owed">
            {intl.formatMessage(message('retail.pay.willOwe'), {
              amount: formatMoney(owed, currency, format),
              customer: chosen.name,
            })}
          </p>
        )}
        <p className="dialog-note under">{label(note)}</p>
        {error && (
          <p role="alert" className="error">
            <ProblemText said={error} />
          </p>
        )}
        <div className="modal-actions">
          <span className="dialog-hint">
            <kbd>Tab</kbd> {label('dialog.tabHint')}
          </span>
          <button type="button" className="journal-button primary" disabled={busy || mismatch !== null} onClick={() => void post()}>
            {label('retail.pay.post')}
            <kbd aria-hidden="true">Ctrl+Enter</kbd>
          </button>
          <button type="button" className="journal-button" disabled={busy} onClick={onClose}>
            {label('journal.confirm.cancel')}
            <kbd aria-hidden="true">Esc</kbd>
          </button>
        </div>
      </div>
    </DocumentDialog>
    {/* Beside the window, not inside it: React bubbles a portal's keys to its ancestors, and Ctrl+Enter there posts. */}
    {choosing && (
      <ReferenceSelect
        entity="customer"
        ariaLabel={label('form.field.customer')}
        value=""
        label=""
        arrange={naming}
        onChange={(id, name) => setChosen({ id, name })}
        onlyWindow={() => setChoosing(false)}
      />
    )}
    </>
  )
}
