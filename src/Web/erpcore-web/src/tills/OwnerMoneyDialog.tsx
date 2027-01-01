import { useEffect, useId, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { isLimited, ownWarehouses } from '../auth/session'
import { ProblemText } from '../components/ProblemText'
import { DecimalInput } from '../documents/DecimalInput'
import { DocumentDialog } from '../documents/DocumentDialog'
import { showTyped } from '../documents/draft'
import { useFailureText } from '../documents/useFailureText'
import { useLostAnswer } from '../documents/useLostAnswer'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { amountWire } from '../components/amountMark'
import type { ActionKeys } from '../sales/actionKeys'
import { listWarehouses, type WarehouseName } from '../sales/api'
import { useCompanyToday, useOwnDayOnly } from '../today'
import { recordOwnerMoney, type MoveMethod, type OwnerMoney, type OwnerMoneyInput, type Till } from './api'
import { OWNER_DID, placeName } from './moveText'
import { AMOUNT, TillAfter, opposite } from './TillAfter'
import { missingMoney } from '../documents/missingMoney'

const DIRECTIONS = ['in', 'out'] as const

/** Money a till is short of (decision 222): the window opens to record the owner putting it in. */
export type Lacking = {
  amount: string
  /** What the button that fills the amount calls it. */
  words: 'ownerMoney.short' | 'ownerMoney.unrecorded'
  /** The day the money has to be in the till; without it the company's today. */
  date?: string
  /** Called instead of showing the record, once money put in is saved. */
  onRecorded: (record: OwnerMoney) => void
}

type Props = {
  /** The till on screen: the window starts there. `undefined` for all of them together. */
  tillId?: string | null
  /** The tills and what they hold; empty while they are read again. */
  tills: readonly Till[]
  currency: string
  /** The screen's keys: a record repeated after a lost answer must reuse its key, also after the window was closed. */
  keys: ActionKeys
  /** The tills may have changed: after a save and after a lost answer. */
  onChanged: () => void
  onClose: () => void
  lacking?: Lacking
}

/** Records money the owner put into the company or took out of it: neither a sale nor an expense. */
export function OwnerMoneyDialog({ tillId, tills, currency, keys, onChanged, onClose, lacking }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useFailureText()
  const lostAnswer = useLostAnswer()
  const { user } = useAuth()
  // The bank is the company's: a member limited to some shops records the till only.
  const limited = isLimited(user)
  const ids = useId()
  const [warehouses, setWarehouses] = useState<readonly WarehouseName[] | null>(null)
  const [shopChosen, setShop] = useState<string | null>(null)
  // No way is chosen beforehand: put in and took out must not be confused. Money a till is short of is put in.
  const [direction, setDirection] = useState<'in' | 'out' | null>(lacking ? 'in' : null)
  const [method, setMethod] = useState<MoveMethod>('cash')
  const [amount, setAmount] = useState('')
  // A member limited to some shops records on the company's today only.
  const [date, setDate] = useState((!limited && lacking?.date) || '')
  const ownDay = useOwnDayOnly(useCompanyToday((today) => setDate((typed) => typed || today)))
  const [comment, setComment] = useState('')
  const [error, setError] = useState<Said | null>(null)
  const [busy, setBusy] = useState(false)
  const [recorded, setRecorded] = useState<OwnerMoney | null>(null)
  // The last read of the tills, kept while the next one is on its way.
  const [known, setKnown] = useState(tills)
  if (tills.length > 0 && tills !== known) setKnown(tills)

  const label = (key: MessageKey) => intl.formatMessage(message(key))

  useEffect(() => {
    const abort = new AbortController()
    listWarehouses(abort.signal).then(
      (list) => !abort.signal.aborted && setWarehouses(list),
      (cause: unknown) => !abort.signal.aborted && setError(reason(cause)),
    )
    return () => abort.abort()
    // The failure text reads the locale; a language change must not ask again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  // Nothing new goes into a closed shop; a company without warehouses has one till and nothing to name.
  const shops = ownWarehouses(user, warehouses ?? []).filter((warehouse) => warehouse.isActive !== false)
  const single = warehouses?.length === 0
  const shop = shops.find((warehouse) => warehouse.id === shopChosen) ?? shops.find((warehouse) => warehouse.id === tillId) ?? shops.at(0)
  const atTill = method === 'cash'
  const ready = warehouses !== null && (!atTill || single || shop !== undefined)

  const wire = amountWire(amount)
  const typed = AMOUNT.test(wire) ? wire : null
  const till = atTill && ready ? known.find((row) => row.warehouseId === (shop?.id ?? null)) : undefined
  // After a lost answer the balances are read again and may hold this very record: no "after" until the form says something else.
  const said = JSON.stringify([direction, method, shop?.id, wire, date, comment.trim()])
  const [lost, setLost] = useState<string | null>(null)

  async function save(event: FormEvent) {
    event.preventDefault()
    // The money is on its way: a second Enter must not record it again.
    if (busy || !ready) return
    if (!direction) {
      setError({ text: label('refusal.payments.direction_invalid') })
      return
    }
    if (!wire || !date) {
      setError({ text: label(missingMoney(event.currentTarget as HTMLFormElement, !wire, !date)) })
      return
    }
    const input: OwnerMoneyInput = {
      date,
      direction,
      method,
      amount: wire,
      ...(atTill && shop && { warehouseId: shop.id }),
      ...(comment.trim() && { comment: comment.trim() }),
    }
    setError(null)
    setBusy(true)
    try {
      const record = await keys.run(`owner-money:${JSON.stringify(input)}`, (key) => recordOwnerMoney(input, key))
      onChanged()
      // Money taken out is not what was missing: its record is shown as any other.
      if (lacking && record.direction === 'in') lacking.onRecorded(record)
      else setRecorded(record)
    } catch (cause) {
      const unknown = lostAnswer(cause, 'lost.checkList')
      if (unknown) {
        setLost(said)
        onChanged()
      }
      setError(unknown ?? inSentence(reason(cause), (said) => intl.formatMessage(message('move.failed'), { reason: said })))
    } finally {
      setBusy(false)
    }
  }

  if (recorded) {
    const facts = [
      recorded.number,
      label(OWNER_DID[recorded.direction]),
      placeName(intl, recorded.method, recorded.warehouseId, recorded.warehouseName),
      formatDate(recorded.date, format),
    ]
    return (
      <DocumentDialog title={label('ownerMoney.title')} onClose={onClose}>
        <div className="expense-recorded">
          <p role="status">
            <span aria-hidden="true">✓ </span>
            {label('move.recorded')}
          </p>
          <strong>
            <MoneyText amount={recorded.amount} currency={recorded.currency} />
          </strong>
          <p className="muted">{facts.join(' · ')}</p>
        </div>
        <div className="modal-actions">
          <button type="button" className="journal-button primary" autoFocus onClick={onClose}>
            {label('expense.close')}
          </button>
        </div>
      </DocumentDialog>
    )
  }

  const placeLabel: MessageKey = direction === 'in' ? 'ownerMoney.into' : direction === 'out' ? 'move.from' : 'ownerMoney.place'

  return (
    <DocumentDialog title={label('ownerMoney.title')} onClose={onClose}>
      <form noValidate onSubmit={(event) => void save(event)}>
        <fieldset className="expense-articles">
          <legend>{label('ownerMoney.question')}</legend>
          {DIRECTIONS.map((way) => (
            <label key={way}>
              <input
                type="radio"
                name={`${ids}direction`}
                value={way}
                checked={direction === way}
                onChange={() => {
                  setDirection(way)
                  setError(null)
                }}
              />
              <span>{label(OWNER_DID[way])}</span>
            </label>
          ))}
        </fieldset>
        <div className="dialog-fields">
          {!limited && (
            <label>
              {label(placeLabel)}
              <select
                value={method}
                onChange={(event) => {
                  setMethod(event.target.value as MoveMethod)
                  setError(null)
                }}
              >
                <option value="cash">{label('expense.from.till')}</option>
                <option value="bank">{label('expense.from.bank')}</option>
              </select>
            </label>
          )}
          {atTill && shops.length > 1 && (
            <label>
              {label('expense.shop')}
              <select
                value={shop?.id ?? ''}
                onChange={(event) => {
                  setShop(event.target.value)
                  setError(null)
                }}
              >
                {shops.map((warehouse) => (
                  <option key={warehouse.id} value={warehouse.id}>
                    {warehouse.name}
                  </option>
                ))}
              </select>
            </label>
          )}
          {lacking ? (
            <div className="field">
              {/* The input names itself; this is the word on screen. */}
              <span aria-hidden="true">{label('payment.amount')}</span>
              <div className="supplier-pay-amount">
                <DecimalInput
                  money
                  autoFocus
                  label={label('payment.amount')}
                  value={amount}
                  show={(text) => showTyped(text, format)}
                  onChange={setAmount}
                />
                <button type="button" className="journal-button" onClick={() => setAmount(lacking.amount)}>
                  {intl.formatMessage(message(lacking.words), { amount: formatMoney(lacking.amount, currency, format) })}
                </button>
              </div>
            </div>
          ) : (
            <label>
              {label('payment.amount')}
              <DecimalInput money label={label('payment.amount')} value={amount} show={(text) => showTyped(text, format)} onChange={setAmount} />
            </label>
          )}
          <label>
            {label('payment.date')}
            <input type="date" {...ownDay} value={date} onChange={(event) => setDate(event.target.value)} />
          </label>
          <label>
            {label('form.field.comment')}
            <input
              type="text"
              autoComplete="off"
              maxLength={500}
              value={comment}
              aria-describedby={`${ids}comment`}
              onChange={(event) => setComment(event.target.value)}
            />
          </label>
          <p id={`${ids}comment`} className="dialog-note">
            {label('form.field.comment.hint')}
          </p>
          <p className="dialog-note">{label('ownerMoney.hint')}</p>
        </div>
        {till && (
          <TillAfter
            name={shops.length > 1 && shop ? placeName(intl, 'cash', shop.id, shop.name) : label('till.inTill')}
            balance={till.balance}
            // Until the way is chosen only what is there now is shown.
            change={typed && direction && lost !== said ? (direction === 'out' ? opposite(typed) : typed) : null}
            currency={currency}
          />
        )}
        {error && (
          <p role="alert" className="error">
            <ProblemText said={error} />
          </p>
        )}
        <div className="modal-actions">
          <span className="dialog-hint">
            <kbd>Tab</kbd> {label('dialog.tabHint')}
          </span>
          <button type="submit" className="journal-button primary" disabled={busy || !ready}>
            {typed ? intl.formatMessage(message('expense.save'), { amount: formatMoney(typed, currency, format) }) : label('form.action.save')}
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
