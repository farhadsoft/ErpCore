import { useEffect, useId, useRef, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited } from '../auth/session'
import { ProblemText } from '../components/ProblemText'
import { Skeleton } from '../components/states'
import { DecimalInput } from '../documents/DecimalInput'
import { DocumentDialog } from '../documents/DocumentDialog'
import { isNotPositive } from '../documents/money'
import { showTyped } from '../documents/draft'
import { TillField, useTill } from '../documents/TillField'
import { useFailureText } from '../documents/useFailureText'
import { useLostAnswer } from '../documents/useLostAnswer'
import { PAID_FROM } from '../expenses/expenseText'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { Said } from '../i18n/useProblemTitle'
import { addDecimals } from '../journal/decimal'
import { ProblemError } from '../metadata/api'
import { amountWire } from '../components/amountMark'
import type { ActionKeys } from '../sales/actionKeys'
import { listTills, type Till } from '../tills/api'
import { OwnerMoneyDialog } from '../tills/OwnerMoneyDialog'
import { opposite, TillAfter } from '../tills/TillAfter'
import { useCompanyToday, useOwnDayOnly } from '../today'
import { allocate, type Part } from './allocate'
import { paySupplier, readPayable, type Payable, type SupplierPayment } from './api'
import { debtName } from './text'

const SUM = /^\d+(\.\d{1,2})?$/
const isZero = (amount: string) => /^-?0+(\.0+)?$/.test(amount)
const less = (amount: string, taken: string) => addDecimals([amount, opposite(taken)])

/** The till the cash leaves: the one chosen, or the one the server takes when there is nothing to choose. */
function tillOf(rows: readonly Till[], chosen: string, asked: boolean): Till | undefined {
  if (chosen) return rows.find((row) => row.warehouseId === chosen)
  if (asked) return undefined
  const shops = rows.filter((row) => row.warehouseId !== null && row.active)
  if (shops.length === 1) return shops[0]
  return shops.length === 0 ? rows.find((row) => row.warehouseId === null) : undefined
}

/** What the window says after a save: the payment, what it went to and what is left. */
type Recorded = { payment: SupplierPayment; parts: Part[]; left: string | null; inTill: string | null }

type Props = {
  supplierId: string
  /** The screen's keys: a payment repeated after a lost answer must reuse its key, also after the window was closed. */
  keys: ActionKeys
  /** The debt may have changed: after a save and after a lost answer. */
  onChanged: () => void
  onClose: () => void
}

/**
 * One payment to a supplier. It names no receipt: the debts are closed oldest first, and the window shows which before the money
 * is sent. Cash above what the program has in the till is asked about first (decision 222): the owner's money may be missing.
 */
export function PaySupplierDialog({ supplierId, keys, onChanged, onClose }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const failure = useFailureText()
  const lostAnswer = useLostAnswer()
  const { user } = useAuth()
  const id = useId()
  const entry = useRef<HTMLDivElement>(null)
  const [account, setAccount] = useState<Payable | null>(null)
  // Null while they are read.
  const [tills, setTills] = useState<readonly Till[] | null>(null)
  // Whether the question about a till that does not hold the sum is on, or the owner's money is being recorded from it.
  const [step, setStep] = useState<'form' | 'ask' | 'owner'>('form')
  // Back from the question the keyboard is in the amount again.
  const [asked, setAsked] = useState(false)
  /** The owner's money recorded from the question, and how often it was: the tills are read again each time. */
  const [added, setAdded] = useState<{ amount: string; times: number } | null>(null)
  const [method, setMethod] = useState<'cash' | 'bank'>('cash')
  const till = useTill(null, method)
  const [amount, setAmount] = useState('')
  const [date, setDate] = useState('')
  const ownDay = useOwnDayOnly(useCompanyToday((today) => setDate((typed) => typed || today)))
  /** `refused`: the server answered no, so it is certain that nothing was recorded. */
  const [error, setError] = useState<{ said: Said; refused?: boolean } | null>(null)
  /** The sum was above the debt: what may be paid, and on which day when the day sets the limit. */
  const [over, setOver] = useState<{ most: string; date?: string } | null>(null)
  const [busy, setBusy] = useState(false)
  /** The payments whose answer was lost, as they were sent. */
  const [lost, setLost] = useState<readonly string[]>([])
  /** An answer was lost: the till may hold less than was read, for as long as this window is open. */
  const unsure = lost.length > 0
  /** An answer was lost, here or in the owner's window: the tills are read again before the next question. */
  const stale = useRef(false)
  const gone = useRef(false)
  const [recorded, setRecorded] = useState<Recorded | null>(null)

  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const money = (value: string) => formatMoney(value, account!.currency, format)

  useEffect(() => {
    const abort = new AbortController()
    readPayable(supplierId, abort.signal).then(
      (next) => !abort.signal.aborted && setAccount(next),
      (cause: unknown) => !abort.signal.aborted && setError({ said: failure(cause) }),
    )
    return () => abort.abort()
    // The failure text reads the locale; a language change must not ask again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [supplierId])

  const times = added?.times ?? 0
  useEffect(() => {
    const abort = new AbortController()
    // Without the right to read the tills the window only leaves out what they hold.
    listTills(abort.signal).then(
      (list) => !abort.signal.aborted && setTills(list.rows),
      () => !abort.signal.aborted && setTills([]),
    )
    return () => abort.abort()
  }, [times])

  useEffect(() => {
    gone.current = false
    return () => {
      gone.current = true
    }
  }, [])

  /** The tills as they are now; null when no answer came, and then what was read before stays. */
  async function readAgain(): Promise<readonly Till[] | null> {
    try {
      const { rows } = await listTills(new AbortController().signal)
      stale.current = false
      setTills(rows)
      return rows
    } catch {
      return null
    }
  }

  const wire = amountWire(amount)
  const typed = SUM.test(wire) && !isZero(wire)
  const drawn = method === 'cash' ? tillOf(tills ?? [], till.value, till.shown) : undefined
  const reading = method === 'cash' && tills === null
  /** What the till would hold after the payment. */
  const rest = drawn && typed ? less(drawn.balance, wire) : null
  // A member limited to shops who may not undo payments is stopped by the server (decision 193): there is nothing to ask.
  const stopped = isLimited(user) && !can(user, 'payments.reverse')

  const inputOf = (debtor: Payable) => ({
    supplierId,
    date,
    method,
    amount: wire,
    owed: debtor.owed,
    ...(till.warehouseId && { warehouseId: till.warehouseId }),
  })

  async function save(event: FormEvent) {
    event.preventDefault()
    // The money is on its way: a second Enter must not pay it again.
    if (busy || !account || reading) return
    till.clearRefusal()
    setOver(null)
    if (!typed || !date) {
      setError({ said: { text: label(typed ? 'refusal.payments.date_invalid' : 'refusal.payments.amount_invalid') } })
      return
    }
    // The same payment again after its answer was lost is not asked about: the server answers it without paying twice.
    if (lost.includes(JSON.stringify(inputOf(account)))) {
      void send()
      return
    }
    let from = drawn
    if (stale.current && method === 'cash') {
      setBusy(true)
      const rows = await readAgain()
      // Closed while the tills were read: nothing is sent.
      if (gone.current) return
      setBusy(false)
      if (rows) from = tillOf(rows, till.value, till.shown)
    }
    const after = from && less(from.balance, wire)
    // A sum above the debt is refused by the server.
    const short = !!after && after.startsWith('-') && !isZero(after) && allocate(account.debts, wire).some((part) => part.take)
    if (short && !stopped) {
      setError(null)
      setAsked(true)
      setStep('ask')
      return
    }
    void send(from)
  }

  async function send(from = drawn) {
    if (busy || !account) return
    setStep('form')
    const input = inputOf(account)
    setError(null)
    setBusy(true)
    try {
      const payment = await keys.run(`supplier-payment:${JSON.stringify(input)}`, (key) => paySupplier(input, key))
      setRecorded({
        payment,
        parts: allocate(account.debts, wire).filter((part) => part.take),
        left: less(account.owed, wire),
        // A repeat answers with the payment made before: the till read since may already be without it.
        inTill: from && !lost.includes(JSON.stringify(input)) ? less(from.balance, wire) : null,
      })
      onChanged()
    } catch (cause) {
      const unknown = lostAnswer(cause, 'lost.checkList')
      if (unknown) {
        // The debt is not read again: the same sum against the same debt reuses the key, so it cannot be paid twice.
        setError({ said: unknown })
        setLost((sent) => [...sent, JSON.stringify(input)])
        stale.current = true
        onChanged()
      } else if (!(await till.refused(cause))) {
        const code = cause instanceof ProblemError ? cause.code : undefined
        const limit = cause instanceof ProblemError ? cause.price : undefined
        if (limit?.code === 'payments.exceeds_outstanding') {
          setOver(limit)
          entry.current?.querySelector('input')?.focus()
          return
        }
        const said = failure(cause)
        setError({ said, refused: true })
        if (code === 'payments.debt_changed') {
          await readPayable(supplierId, new AbortController().signal).then(
            (next) => {
              setAccount(next)
              // Somebody else may have paid all of it: then there is nothing to pay again.
              const key = isNotPositive(next.owed) ? 'moneyRefusal.debtGone' : 'moneyRefusal.debtChanged'
              const text = intl.formatMessage(message(key), {
                supplier: next.supplierName,
                owed: formatMoney(next.owed, next.currency, format),
              })
              setError({ said: { ...said, text }, refused: true })
            },
            () => undefined,
          )
          onChanged()
        }
      }
    } finally {
      setBusy(false)
    }
  }

  if (recorded && account) {
    const { payment } = recorded
    const facts = [payment.number, payment.supplierName, label(PAID_FROM[payment.method]), payment.warehouseName, formatDate(payment.date, format)]
    return (
      <DocumentDialog title={label('supplierPayments.pay.title')} onClose={onClose} className="supplier-pay">
        <div className="expense-recorded">
          <p role="status">
            <span aria-hidden="true">✓ </span>
            {label('supplierPayments.pay.recorded')}
          </p>
          <strong>
            <MoneyText amount={payment.amount} currency={payment.currency} />
          </strong>
          <p className="muted">{facts.filter(Boolean).join(' · ')}</p>
        </div>
        <dl className="dialog-summary">
          {recorded.parts.map((part) => (
            <div key={part.debt.id}>
              <dt>
                {debtName(intl, part.debt)} · {label(isZero(part.left) ? 'supplierPayments.pay.paidOff' : 'supplierPayments.pay.inPart')}
              </dt>
              <dd>{money(part.take!)}</dd>
            </div>
          ))}
          {recorded.left !== null && (
            <div className="dialog-summary-total">
              <dt>{label('supplierPayments.pay.debtLeft')}</dt>
              <dd>{money(recorded.left)}</dd>
            </div>
          )}
          {recorded.inTill !== null && (
            <div>
              <dt>{label('supplierPayments.pay.tillLeft')}</dt>
              <dd>{money(recorded.inTill)}</dd>
            </div>
          )}
        </dl>
        <div className="modal-actions">
          <button type="button" className="journal-button primary" autoFocus onClick={onClose}>
            {label('expense.close')}
            <kbd aria-hidden="true">Enter</kbd>
          </button>
        </div>
      </DocumentDialog>
    )
  }

  // A refused sum splits nothing and promises no figure.
  const parts = account ? allocate(account.debts, typed && !over ? wire : '0') : []
  const taken = addDecimals(['0.00', ...parts.map((part) => part.take ?? '0')])
  const left = addDecimals(['0.00', ...parts.map((part) => part.left)])
  const closed = parts.filter((part) => part.take && isZero(part.left)).length
  const partly = parts.filter((part) => part.take && !isZero(part.left)).length
  /** The sum can be paid as typed: only then is there an "after". */
  const split = closed + partly > 0
  const overText =
    over &&
    account &&
    intl.formatMessage(message(over.date ? 'supplierPayments.pay.overOnDay' : 'supplierPayments.pay.over'), {
      amount: money(over.most),
      supplier: account.supplierName,
      typed: money(wire),
      date: over.date ? formatDate(over.date, format) : '',
    })

  if (step === 'owner' && account && drawn && rest !== null) {
    return (
      <OwnerMoneyDialog
        tillId={drawn.warehouseId}
        tills={tills ?? []}
        currency={account.currency}
        keys={keys}
        onChanged={onChanged}
        onClose={() => {
          // A record whose answer was lost may be in the till.
          stale.current = true
          setStep('form')
          void readAgain()
        }}
        lacking={{
          amount: opposite(rest),
          words: 'ownerMoney.short',
          date,
          onRecorded: (record) => {
            setAdded({ amount: record.amount, times: times + 1 })
            setTills(null)
            setStep('form')
          },
        }}
      />
    )
  }

  if (step === 'ask' && account && drawn && rest !== null) {
    return (
      <DocumentDialog title={label('supplierPayments.pay.title')} onClose={() => setStep('form')} className="supplier-pay">
        <div className="till-ask">
          <p className="till-ask-title" id={`${id}ask`}>
            {intl.formatMessage(message('supplierPayments.pay.ask.title'), {
              hasShop: drawn.name ? 'yes' : 'no',
              shop: drawn.name ?? '',
            })}
          </p>
          <dl className="dialog-summary">
            <div>
              <dt>{label('till.inTill')}</dt>
              <dd>{money(drawn.balance)}</dd>
            </div>
            <div>
              <dt>{intl.formatMessage(message('supplierPayments.pay.ask.payment'), { supplier: account.supplierName })}</dt>
              <dd>{money(opposite(wire))}</dd>
            </div>
            <div className="dialog-summary-total">
              <dt>{label('supplierPayments.pay.ask.after')}</dt>
              <dd>{money(rest)}</dd>
            </div>
          </dl>
          <p id={`${id}hint`}>{label('supplierPayments.pay.ask.hint')}</p>
        </div>
        <div className="modal-actions">
          <button
            type="button"
            className="journal-button primary"
            autoFocus
            aria-describedby={`${id}ask ${id}hint`}
            onClick={() => setStep('owner')}
          >
            {label('supplierPayments.pay.ask.owner')}
          </button>
          <button type="button" className="journal-button" onClick={() => void send()}>
            {intl.formatMessage(message('supplierPayments.pay.ask.anyway'), { amount: money(wire) })}
          </button>
          <button type="button" className="journal-button" onClick={() => setStep('form')}>
            {label('supplierPayments.pay.ask.back')}
            <kbd aria-hidden="true">Esc</kbd>
          </button>
        </div>
      </DocumentDialog>
    )
  }

  return (
    <DocumentDialog title={label('supplierPayments.pay.title')} onClose={onClose} className="supplier-pay">
      <form noValidate onSubmit={(event) => void save(event)}>
        {/* After a lost answer the payment may be saved, so the line that says it is not goes away. */}
        {added && account && !unsure && (
          <p role="status" className="till-count-done">
            <span aria-hidden="true">✓ </span>
            {intl.formatMessage(message('supplierPayments.pay.ownerRecorded'), { amount: money(added.amount) })}
          </p>
        )}
        {(error || over) && (
          <p role="alert" className="error state-error">
            {(over || error?.refused) && <strong>{label('supplierPayments.pay.notRecorded')} </strong>}
            {error && !over ? <ProblemText said={error.said} /> : overText}
          </p>
        )}
        {!account && !error && <Skeleton />}
        {account && (
          <>
            <p className="supplier-pay-owed">
              <strong>{account.supplierName}</strong>
              <span>
                {intl.formatMessage(message('supplierPayments.pay.debt'), { amount: money(account.owed) })}
              </span>
              <span className="muted">{label('supplierPayments.pay.oldestFirst')}</span>
            </p>
            <div className="dialog-fields">
              <TillField till={till} label="expense.shop" />
              <div className="field" ref={entry}>
                {/* The input names itself; this is the word on screen. */}
                <span aria-hidden="true">{label('payment.amount')}</span>
                <div className="supplier-pay-amount">
                  <DecimalInput
                    money
                    autoFocus={asked}
                    label={label('payment.amount')}
                    value={amount}
                    invalid={over !== null}
                    describedBy={over ? `${id}over` : undefined}
                    show={(value) => showTyped(value, format)}
                    onChange={(value) => {
                      setAmount(value)
                      setOver(null)
                    }}
                  />
                  <button
                    type="button"
                    className="journal-button"
                    onClick={() => {
                      setAmount(account.owed)
                      setOver(null)
                    }}
                  >
                    {intl.formatMessage(message('supplierPayments.pay.all'), { amount: money(account.owed) })}
                  </button>
                </div>
                {over && (
                  <p id={`${id}over`} role="alert" className="field-error">
                    {overText}{' '}
                    {!isZero(over.most) && (
                      <button
                        type="button"
                        className="journal-button"
                        onClick={() => {
                          setAmount(over.most)
                          setOver(null)
                        }}
                      >
                        {intl.formatMessage(message('supplierPayments.pay.use'), { amount: money(over.most) })}
                      </button>
                    )}
                  </p>
                )}
              </div>
              <label>
                {label('expense.from')}
                <select
                  value={method}
                  onChange={(event) => {
                    setMethod(event.target.value as 'cash' | 'bank')
                    till.clearRefusal()
                    setOver(null)
                  }}
                >
                  <option value="cash">{label(PAID_FROM.cash)}</option>
                  <option value="bank">{label(PAID_FROM.bank)}</option>
                </select>
              </label>
              <label>
                {label('payment.date')}
                <input
                  type="date"
                  {...ownDay}
                  value={date}
                  onChange={(event) => {
                    setDate(event.target.value)
                    setOver(null)
                  }}
                />
              </label>
            </div>
            {/* After a lost answer the till may hold less already: no sum is promised. */}
            {drawn && (
              <TillAfter
                name={drawn.name ?? label('till.noShop')}
                balance={drawn.balance}
                change={split && !unsure ? opposite(wire) : null}
                currency={account.currency}
              />
            )}
            {split && (
              <p className="supplier-pay-summary">
                {intl.formatMessage(message('supplierPayments.pay.summary'), { closed, partly })}
                <strong>{intl.formatMessage(message('supplierPayments.pay.after'), { amount: money(left!) })}</strong>
              </p>
            )}
            <div className="records journal supplier-split">
              <table className="journal-table" data-cards>
                <thead>
                  <tr>
                    <th>{label('payables.column.receipt')}</th>
                    <th>{label('journal.column.date')}</th>
                    <th className="amount">{label('payables.column.debt')}</th>
                    <th className="amount">{label('journal.column.amount')}</th>
                    <th className="amount">{label('supplierPayments.pay.leftOwed')}</th>
                    <th>
                      <span className="visually-hidden">{label('journal.column.status')}</span>
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {parts.map(({ debt, take, left: after }) => (
                    <tr key={debt.id}>
                      <td data-card="title">{debtName(intl, debt)}</td>
                      <td data-label={label('journal.column.date')}>{formatDate(debt.date, format)}</td>
                      <td className="amount" data-label={label('payables.column.debt')}>
                        {money(debt.owed)}
                      </td>
                      <td className="amount" data-card="amount" data-empty={over ? true : undefined}>
                        {!over && <strong>{take ? money(take) : '—'}</strong>}
                      </td>
                      <td
                        className="amount"
                        data-label={label('supplierPayments.pay.leftOwed')}
                        data-empty={over ? true : undefined}
                      >
                        {!over && money(after)}
                      </td>
                      <td data-empty={take ? undefined : true}>
                        {take && (
                          <>
                            <span aria-hidden="true">{isZero(after) ? '✓ ' : '◐ '}</span>
                            {label(isZero(after) ? 'supplierPayments.pay.paidOff' : 'supplierPayments.pay.inPart')}
                          </>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
                {parts.length > 1 && (
                  <tfoot>
                    <tr>
                      <th scope="row">{label('expense.total')}</th>
                      <td />
                      <td className="amount">{money(account.owed)}</td>
                      <td className="amount">{!over && money(taken!)}</td>
                      <td className="amount">{!over && money(left!)}</td>
                      <td />
                    </tr>
                  </tfoot>
                )}
              </table>
            </div>
          </>
        )}
        <div className="modal-actions">
          <span className="dialog-hint">
            <kbd>Tab</kbd> {label('dialog.tabHint')}
          </span>
          <button type="submit" className="journal-button primary" disabled={busy || !account || reading}>
            {account && typed
              ? intl.formatMessage(message('expense.save'), { amount: money(wire) })
              : label('form.action.save')}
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
