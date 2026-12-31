import { useId, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited } from '../auth/session'
import { OPENING_BALANCE_COUNTRIES } from '../catalog/openingBalanceCountries'
import { ProblemText } from '../components/ProblemText'
import { LoadError, Skeleton } from '../components/states'
import { DecimalInput } from '../documents/DecimalInput'
import { showTyped } from '../documents/draft'
import { useFailureText } from '../documents/useFailureText'
import { useLostAnswer } from '../documents/useLostAnswer'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { Said } from '../i18n/useProblemTitle'
import { addDecimals } from '../journal/decimal'
import { ReverseForm } from '../journal/ReverseForm'
import { useReason } from '../i18n/useProblemTitle'
import { useRead } from '../ledger/useRead'
import { normalizeDecimal } from '../metadata/fields'
import { OpeningSupplierDebts } from '../payables/OpeningSupplierDebts'
import { ActionKeys } from '../sales/actionKeys'
import {
  listTills,
  readCountry,
  readOpeningDebts,
  readOpenings,
  recordOpening,
  reverseOpening,
  saveStartDate,
  type Opening,
  type Openings,
  type OpeningInput,
  type Till,
} from './api'
import { DebtFile } from './DebtFile'
import type { DebtSide } from './debtFileApi'
import { OpeningDebts } from './OpeningDebts'

/** One figure the company starts with: a till's cash or the money in the bank. */
type Figure = { key: string; method: 'cash' | 'bank'; warehouseId: string | null; name: string; live?: Opening }

const AMOUNT = /^\d+(\.\d{1,2})?$/

/** The figure that counts: not a reversal, and not taken back. */
const liveOf = (rows: readonly Opening[], method: Opening['method'], warehouseId: string | null) =>
  rows.find((row) => row.method === method && row.warehouseId === warehouseId && !row.reversesId && !row.reversedById)

/** The day the company starts to keep its money here, and what was in each till and in the bank when that day began. */
export function OpeningMoney({ atDebts }: { atDebts?: boolean }) {
  const intl = useIntl()
  const { user } = useAuth()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const reason = useReason('journal.forbidden')
  const [version, setVersion] = useState(0)
  const [keys] = useState(() => new ActionKeys())
  const [reversing, setReversing] = useState<Figure | null>(null)
  const [said, setSaid] = useState<MessageKey | null>(null)
  const read = useRead(`openings:${version}`, async (signal) => {
    const [openings, tills] = await Promise.all([readOpenings(signal), listTills(signal)])
    return { openings, tills: tills.rows }
  })
  // The old debts are a read of their own: a failure there leaves the money figures usable. A member limited to shops has none.
  const readsDebts = can(user, 'payments.read') && !isLimited(user)
  const debtsRead = useRead(`openingDebts:${readsDebts}:${version}`, async (signal) => {
    if (!readsDebts) return null
    const [debts, country] = await Promise.all([readOpeningDebts(signal), readCountry(signal)])
    return { rows: debts.rows, country }
  })
  // The fields keep what is typed in them while the figures are read again.
  const [shown, setShown] = useState(read.data)
  if (read.data && read.data !== shown) setShown(read.data)
  const [debts, setDebts] = useState(debtsRead.data)
  if (debtsRead.data && debtsRead.data !== debts) setDebts(debtsRead.data)

  // Where customers' old debts are not entered, a screen opened for the old debts goes to the suppliers'.
  const suppliersOnly = !!debts?.country && !OPENING_BALANCE_COUNTRIES.includes(debts.country)

  function changed(text: MessageKey | null) {
    setSaid(text)
    setVersion((current) => current + 1)
  }

  // The load of old debts from a file takes the page; the page stays behind it, with what was typed on it.
  const [fileOf, setFileOf] = useState<DebtSide | null>(null)
  const [loads, setLoads] = useState(0)
  const fromFile = (side: DebtSide) => {
    setSaid(null)
    setFileOf(side)
  }

  return (
    <>
      {fileOf && shown?.openings.startDate && (
        <DebtFile
          side={fileOf}
          startDate={shown.openings.startDate}
          onClose={() => {
            setFileOf(null)
            setLoads((current) => current + 1)
            changed(null)
          }}
        />
      )}
      <section className="records journal opening-money" aria-busy={read.loading} hidden={fileOf !== null}>
        <div className="journal-heading">
          <h2>{label('nav.item.openingMoney')}</h2>
        </div>
        {said && (
          <p role="status" className="toast">
            {label(said)}
          </p>
        )}
        {read.failure !== null && (
          <LoadError
            text={intl.formatMessage(message('journal.error'), { reason: reason(read.failure) })}
            cause={read.failure}
            onRetry={read.retry}
          />
        )}
        {!shown && read.loading && <Skeleton />}
        {shown && (
          <Figures
            openings={shown.openings}
            tills={shown.tills}
            enters={can(user, 'payments.opening')}
            keys={keys}
            owes={(debts?.rows.length ?? 0) > 0}
            onChanged={changed}
            onReverse={(figure) => {
              setSaid(null)
              setReversing(figure)
            }}
          />
        )}
        {readsDebts && debtsRead.failure !== null && (
          <LoadError
            text={intl.formatMessage(message('journal.error'), { reason: reason(debtsRead.failure) })}
            cause={debtsRead.failure}
            onRetry={debtsRead.retry}
          />
        )}
        {shown && readsDebts && debts && shown.openings.startDate !== null && (
          <OpeningDebts
            rows={debts.rows}
            country={debts.country}
            startDate={shown.openings.startDate}
            currency={shown.openings.currency}
            enters={can(user, 'payments.opening')}
            pays={can(user, 'payments.write')}
            keys={keys}
            onChanged={changed}
            onAsk={() => setSaid(null)}
            arrive={atDebts}
            onFromFile={() => fromFile('customer')}
          />
        )}
        {reversing?.live && (
          <ReverseForm
            title="opening.reverse.title"
            record={reversing.live}
            undated={{ closed: 'opening.reverse.closed' }}
            hint="opening.reverse.hint"
            action="journal.action.cancelRecord"
            personalHint="journal.reverse.hintPersonal"
            send={(input, key) => reverseOpening(reversing.live!.id, input.reason, key)}
            keys={keys}
            onReversed={() => {
              setReversing(null)
              changed('opening.reverse.done')
            }}
            onClose={(stale) => {
              setReversing(null)
              if (stale) changed(null)
            }}
          >
            <dl className="dialog-summary">
              <div>
                <dt>{label('opening.where')}</dt>
                <dd>{reversing.name}</dd>
              </div>
              <Amount label={label('payment.amount')} opening={reversing.live} />
            </dl>
          </ReverseForm>
        )}
        {/* Debts are dated the start date, and they are cost figures: without the right to see costs they are not shown. */}
        {shown?.openings.startDate && can(user, 'payments.out') && can(user, 'inventory.cost.read') && <OpeningSupplierDebts currency={shown.openings.currency} arrive={atDebts && suppliersOnly} reload={loads} onFromFile={() => fromFile('supplier')} />}
      </section>
    </>
  )
}

function Amount({ label, opening }: { label: string; opening: Opening }) {
  return (
    <div className="dialog-summary-total">
      <dt>{label}</dt>
      <dd>
        <MoneyText amount={opening.amount} currency={opening.currency} />
      </dd>
    </div>
  )
}

type FiguresProps = {
  openings: Openings
  tills: readonly Till[]
  enters: boolean
  keys: ActionKeys
  /** Whether an old debt stands: the start date cannot move under it. */
  owes: boolean
  onChanged: (said: MessageKey | null) => void
  onReverse: (figure: Figure) => void
}

function Figures({ openings, tills, enters, keys, owes, onChanged, onReverse }: FiguresProps) {
  const intl = useIntl()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const { startDate, currency, rows } = openings
  const shops = tills.filter((till) => till.warehouseId !== null)
  const cash = (warehouseId: string | null, name: string): Figure => ({
    key: warehouseId ?? 'none',
    method: 'cash',
    warehouseId,
    name: intl.formatMessage(message('opening.till'), { name }),
    live: liveOf(rows, 'cash', warehouseId),
  })
  const noShop = cash(null, label('till.noShop'))
  const figures: Figure[] = [
    // A closed shop takes no new figure, but the one it has still counts.
    ...shops.map((till) => ({ till, figure: cash(till.warehouseId, till.name ?? '') })).filter(({ till, figure }) => till.active || figure.live).map(({ figure }) => figure),
    // Cash without a shop starts only in a company that has none.
    ...(shops.length === 0 || noShop.live ? [noShop] : []),
    { key: 'bank', method: 'bank', warehouseId: null, name: label('opening.bank'), live: liveOf(rows, 'bank', null) },
  ]
  const entered = figures.flatMap((figure) => (figure.live ? [figure.live.amount] : []))
  const total = addDecimals(entered)

  return (
    <>
      <StartDate date={startDate} changes={enters && entered.length === 0 && !owes} onSaved={() => onChanged('form.saved')} />
      <p className="muted">{label('opening.once')}</p>
      {startDate !== null && (
        <>
          <div className="opening-heading">
            <h3>{label('opening.money')}</h3>
            <span>
              {entered.length > 0 && total !== null ? <MoneyText amount={total} currency={currency} /> : label('opening.none')}
            </span>
          </div>
          <ul className="opening-figures">
            {figures.map((figure) => (
              <li key={figure.key}>
                {figure.live ? (
                  <Entered figure={figure} opening={figure.live} reverses={enters} onReverse={() => onReverse(figure)} />
                ) : enters ? (
                  <Enter figure={figure} startDate={startDate} keys={keys} onChanged={onChanged} />
                ) : (
                  <>
                    <strong>{figure.name}</strong>
                    <span className="muted">{label('opening.none')}</span>
                  </>
                )}
              </li>
            ))}
          </ul>
        </>
      )}
    </>
  )
}

/** The company's start date. It can be moved only while no figure relies on it. */
function StartDate({ date, changes, onSaved }: { date: string | null; changes: boolean; onSaved: () => void }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const failure = useFailureText()
  const id = useId()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const [open, setOpen] = useState(false)
  const [typed, setTyped] = useState(date ?? '')
  const [error, setError] = useState<Said | null>(null)
  const [busy, setBusy] = useState(false)

  async function save(event: FormEvent) {
    event.preventDefault()
    if (busy) return
    if (!typed) {
      setError({ text: label('refusal.payments.date_invalid') })
      return
    }
    setError(null)
    setBusy(true)
    try {
      await saveStartDate(typed)
      setOpen(false)
      onSaved()
    } catch (cause) {
      setError(failure(cause))
    } finally {
      setBusy(false)
    }
  }

  return (
    <>
      <p className="opening-start">
        <strong>
          {date === null
            ? label('opening.start.none')
            : intl.formatMessage(message('opening.start'), { date: formatDate(date, format) })}
        </strong>
        {date !== null && changes && !open && (
          <button
            type="button"
            className="inline-action"
            onClick={() => {
              setTyped(date)
              setOpen(true)
            }}
          >
            {label('opening.start.change')}
          </button>
        )}
      </p>
      {changes && (date === null || open) && (
        <form className="opening-form" noValidate onSubmit={(event) => void save(event)}>
          <label>
            {label('opening.start.label')}
            <input
              type="date"
              value={typed}
              aria-invalid={error ? true : undefined}
              aria-describedby={`${id}hint${error ? ` ${id}error` : ''}`}
              onChange={(event) => setTyped(event.target.value)}
            />
          </label>
          <button type="submit" className="journal-button primary" disabled={busy}>
            {label('form.action.save')}
          </button>
          <p id={`${id}hint`} className="muted">
            {label('opening.start.hint')}
          </p>
          {error && (
            <p id={`${id}error`} role="alert" className="field-error">
              <ProblemText said={error} />
            </p>
          )}
        </form>
      )}
    </>
  )
}

const WAITING: Partial<Record<Opening['books'], MessageKey>> = { pending: 'expense.books.pending', failed: 'expense.books.failed' }

function Entered({ figure, opening, reverses, onReverse }: { figure: Figure; opening: Opening; reverses: boolean; onReverse: () => void }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const waiting = WAITING[opening.books]
  return (
    <>
      <strong>{figure.name}</strong>
      <span className="muted">{formatDate(opening.date, format)}</span>
      <span className="opening-amount">
        <MoneyText amount={opening.amount} currency={opening.currency} />
      </span>
      {waiting && <span className="muted">{label(waiting)}</span>}
      {reverses && !waiting && (
        <button type="button" className="journal-button" aria-label={`${label('journal.action.cancelRecord')}: ${figure.name}`} onClick={onReverse}>
          {label('journal.action.cancelRecord')}
        </button>
      )}
    </>
  )
}

type EnterProps = { figure: Figure; startDate: string; keys: ActionKeys; onChanged: (said: MessageKey | null) => void }

/** The fields of one figure. A shop's till may start later than the company; the bank starts with it. */
function Enter({ figure, startDate, keys, onChanged }: EnterProps) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const failure = useFailureText()
  const lostAnswer = useLostAnswer()
  const id = useId()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const dated = figure.warehouseId !== null
  const [typedDate, setTypedDate] = useState<string | null>(null)
  const date = typedDate ?? startDate
  const [amount, setAmount] = useState('')
  const [error, setError] = useState<Said | null>(null)
  const [busy, setBusy] = useState(false)

  async function save(event: FormEvent) {
    event.preventDefault()
    // The figure is on its way: a second Enter must not send it again.
    if (busy) return
    const wire = normalizeDecimal(amount.trim())
    if (!AMOUNT.test(wire) || (dated && !date)) {
      setError({ text: label(AMOUNT.test(wire) ? 'refusal.payments.date_invalid' : 'opening.amount.invalid') })
      return
    }
    const input: OpeningInput = {
      method: figure.method,
      amount: wire,
      ...(figure.warehouseId !== null && { date, warehouseId: figure.warehouseId }),
    }
    setError(null)
    setBusy(true)
    try {
      await keys.run(`opening:${JSON.stringify(input)}`, (key) => recordOpening(input, key))
      onChanged('form.saved')
    } catch (cause) {
      const lost = lostAnswer(cause, 'lost.checkFigures')
      setError(lost ?? failure(cause))
      // It may be recorded after all: the figures are read again.
      if (lost) onChanged(null)
    } finally {
      setBusy(false)
    }
  }

  return (
    <form className="opening-form" noValidate aria-label={figure.name} onSubmit={(event) => void save(event)}>
      <strong>{figure.name}</strong>
      {dated && (
        <label>
          {label('opening.date')}
          <input type="date" value={date} onChange={(event) => setTypedDate(event.target.value)} />
        </label>
      )}
      <label>
        {label('payment.amount')}
        <DecimalInput
          label={label('payment.amount')}
          value={amount}
          invalid={error !== null}
          describedBy={[figure.method === 'bank' && `${id}hint`, error && `${id}error`].filter(Boolean).join(' ') || undefined}
          show={(wire) => showTyped(wire, format)}
          onChange={setAmount}
        />
      </label>
      <button type="submit" className="journal-button primary" disabled={busy}>
        {label('form.action.save')}
      </button>
      {figure.method === 'bank' && (
        <p id={`${id}hint`} className="muted">
          {label('opening.bank.hint')}
        </p>
      )}
      {error && (
        <p id={`${id}error`} role="alert" className="field-error">
          <ProblemText said={error} />
        </p>
      )}
    </form>
  )
}
