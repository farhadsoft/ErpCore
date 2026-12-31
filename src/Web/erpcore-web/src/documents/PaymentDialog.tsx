import { useCallback, useEffect, useRef, useState, type FormEvent, type KeyboardEvent } from 'react'
import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { addDecimals } from '../journal/decimal'
import type { Payment } from '../journal/api'
import { ProblemError } from '../metadata/api'
import { normalizeDecimal } from '../metadata/fields'
import type { ActionKeys } from '../sales/actionKeys'
import { createPayment, getReceivable, type PaymentInput, type PaymentMethod, type PaymentTarget } from '../sales/payments'
import { readOpeningDebts, type OpeningDebt } from '../tills/api'
import { CashChange } from './CashChange'
import { DecimalInput } from './DecimalInput'
import { DocumentDialog } from './DocumentDialog'
import { TillField, useTill } from './TillField'
import { showTyped } from './draft'
import { useCompanyToday, useOwnDayOnly } from '../today'
import { useFailureText } from './useFailureText'
import { useLostAnswer } from './useLostAnswer'
import type { Unrecorded } from './namedSale'
import { isAbove, isNotPositive } from './money'
import { ProblemText } from '../components/ProblemText'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { missingMoney } from './missingMoney'

const NOTHING = /^-?0*(\.0*)?$/
/** Nothing, or less than nothing: the buyer is owed money, and that is not an amount to take. */
const NOT_OWED = /^(-.*|0*(\.0*)?)$/

/** A posted invoice, or a debt from before ErpCore: the window pays one of them. */
type Paid = { invoiceId: string; debt?: never } | { debt: OpeningDebt; invoiceId?: never }

type Props = Paid & {
  /** The invoice's shop: the till starts there. An old debt has none. */
  warehouseId?: string | null
  /** The invoice's number, for a refusal to name it; an old debt carries its own. */
  number?: string | null
  /** From a list, whose row the window covers: the window then names the customer and the invoice. */
  customerName?: string | null
  /** The screen's keys: a payment repeated after a lost answer must reuse its key, also after the dialog was closed. */
  keys: ActionKeys
  onPaid: (payment: Payment) => void
  onClose: () => void
  /** Opened right after its invoice was posted: the debt is said, and closing leaves it owed rather than cancels anything. */
  afterPost?: boolean
  /** Money taken as the invoice was posted that did not get recorded: the window says why, filled in as it was typed. */
  unrecorded?: Unrecorded | null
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
export function PaymentDialog({
  invoiceId,
  debt,
  warehouseId,
  number,
  customerName,
  keys,
  onPaid,
  onClose,
  afterPost = false,
  unrecorded,
}: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useFailureText()
  const lost = useLostAnswer()
  const [owed, setOwed] = useState<Owed | null>(null)
  const target: PaymentTarget = debt ? { openingDebtId: debt.id } : { invoiceId }
  const read = (signal?: AbortSignal) => readOwed(target, debt?.customerId ?? '', signal)
  const sent = unrecorded?.sent
  // The first attempt whose answer was lost, until the server refuses it for good.
  const replay = useRef(unrecorded?.lost ? sent : undefined)
  const [date, setDate] = useState(sent?.paymentDate ?? '')
  const ownDay = useOwnDayOnly(useCompanyToday((today) => setDate((typed) => typed || today)))
  const [method, setMethod] = useState<PaymentMethod>(sent?.method ?? 'cash')
  const till = useTill(warehouseId, method)
  const [amount, setAmount] = useState(sent?.amount ?? '')
  const [received, setReceived] = useState('')
  const [error, setError] = useState<Said | null>(unrecorded?.said ?? null)
  const [busy, setBusy] = useState(false)
  // Enter saves in a window nobody has clicked into yet (GH #1590). The form itself takes the focus and no field does: a phone
  // would open its keyboard.
  const takeFocus = useCallback((node: HTMLFormElement | null) => node?.focus(), [])

  function onKeyDown(event: KeyboardEvent<HTMLFormElement>) {
    if (event.key !== 'Enter' || event.target !== event.currentTarget) return
    event.preventDefault()
    if (!event.repeat) event.currentTarget.requestSubmit()
  }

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
      const why = missingMoney(event.currentTarget as HTMLFormElement, !amount.trim(), !date)
      setError({ text: intl.formatMessage(message(why)) })
      return
    }
    const typed: PaymentInput = {
      ...target,
      paymentDate: date,
      method,
      amount: normalizeDecimal(amount.trim()),
      ...(till.warehouseId && { warehouseId: till.warehouseId }),
      // Who took the money at the counter took it on a second attempt too.
      ...(sent?.employeeId && { employeeId: sent.employeeId }),
    }
    // Unchanged, the lost attempt goes again word for word: the server then knows it and records it once.
    const first = replay.current
    const input = first && repeats(typed, first) ? first : typed
    setError(null)
    till.clearRefusal()
    setBusy(true)
    try {
      onPaid(await keys.run(`pay:${JSON.stringify(input)}`, (key) => createPayment(input, key)))
    } catch (cause) {
      const unknown = lost(cause, 'lost.checkList')
      if (unknown) {
        setError(unknown)
        // What was paid may have changed. Figures that cannot be read again are not shown as if they were true.
        const next = await read().catch(() => null)
        setOwed(next)
        if (next) setError(lost(cause, 'lost.checkFigures'))
        setBusy(false)
        return
      }
      replay.current = undefined
      if (!(await till.refused(cause))) {
        const more = cause instanceof ProblemError && cause.code === 'payments.exceeds_outstanding'
        let said = reason(cause, null, owed?.currency)
        if (more) {
          // Someone else may have taken money on it meanwhile: the figures on screen are old, and the server names none.
          const next = await read().catch(() => null)
          if (next) setOwed(next)
          const text = tooMuch(input.amount, next)
          // Without them, the app's sentence for this code names an invoice, which an old debt is not.
          if (text || debt) said = { ...said, text: text ?? label('payment.debt.exceeds') }
        }
        setError(inSentence(said, (text) => intl.formatMessage(message('payment.failed'), { reason: text })))
      }
      setBusy(false)
    }
  }

  /** The same money on the same day into the same till: the till left at the invoice's shop is the one the server takes itself. */
  function repeats(typed: PaymentInput, first: PaymentInput) {
    const apart = addDecimals([typed.amount, `-${first.amount}`])
    return (
      typed.paymentDate === first.paymentDate &&
      typed.method === first.method &&
      apart !== null &&
      NOTHING.test(apart) &&
      (!typed.warehouseId || typed.warehouseId === warehouseId)
    )
  }

  const label = (key: MessageKey) => intl.formatMessage(message(key))

  /** Which document owes how much, and what was typed; null when that cannot be said truthfully. */
  function tooMuch(typed: string, now: Owed | null): string | null {
    const document = debt ? debt.number : number
    if (!document || !now) return null
    if (isNotPositive(now.outstanding)) return intl.formatMessage(message('moneyRefusal.paidInFull'), { number: document })
    if (!isAbove(typed, now.outstanding)) return null
    const money = (value: string) => formatMoney(value, now.currency, format)
    return intl.formatMessage(message('moneyRefusal.overOwed'), {
      number: document,
      owed: money(now.outstanding),
      typed: money(typed),
    })
  }

  return (
    <DocumentDialog title={label('payment.title')} onClose={onClose}>
      <form ref={takeFocus} tabIndex={-1} className="payment-form" onKeyDown={onKeyDown} onSubmit={(event) => void save(event)}>
        {afterPost && owed && !NOT_OWED.test(owed.outstanding) && (
          <p className="state-banner">
            {intl.formatMessage(message('shopDebt.posted'), {
              number: number ?? label('sales.missing'),
              amount: formatMoney(owed.outstanding, owed.currency, format),
            })}
          </p>
        )}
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
            {!debt && customerName !== undefined && (
              <>
                {customerName && (
                  <div>
                    <dt>{label('form.field.customer')}</dt>
                    <dd>{customerName}</dd>
                  </div>
                )}
                {number && (
                  <div>
                    <dt>{label('dayTotal.unpaid.invoice')}</dt>
                    <dd>{number}</dd>
                  </div>
                )}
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
          {method === 'cash' && owed && (
            <CashChange
              amount={normalizeDecimal(amount.trim())}
              currency={owed.currency}
              received={received}
              onReceived={setReceived}
            />
          )}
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
            {label(afterPost ? 'shopDebt.keep' : 'journal.confirm.cancel')}
            <kbd aria-hidden="true">Esc</kbd>
          </button>
        </div>
      </form>
    </DocumentDialog>
  )
}
