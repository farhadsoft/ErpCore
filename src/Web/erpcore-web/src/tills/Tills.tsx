import { useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { Banner, EmptyState, LoadError, Skeleton } from '../components/states'
import { listExpenses, type Expense } from '../expenses/api'
import { ExpenseDialog } from '../expenses/ExpenseDialog'
import { ExpenseState } from '../expenses/ExpenseState'
import { articleName } from '../expenses/expenseText'
import { ReverseExpense } from '../expenses/ReverseExpense'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../journal/useJournal'
import { useRead } from '../ledger/useRead'
import { ActionKeys } from '../sales/actionKeys'
import { listTills, readTillDay, type Till, type TillDay, type TillList } from './api'

const ALL = 'all'
/** The cash of no shop, among the shops' ids. */
const NO_SHOP = 'none'
const keyOf = (till: Till) => till.warehouseId ?? NO_SHOP

/** What the till did today, in the order it is added up; the last three went out. */
const LINES: readonly { figure: 'start' | 'sales' | 'advancesIn' | 'returned' | 'advancesBack' | 'expenses'; label: MessageKey; out?: true }[] = [
  { figure: 'start', label: 'till.day.start' },
  { figure: 'sales', label: 'till.day.sales' },
  { figure: 'advancesIn', label: 'till.day.advancesIn' },
  { figure: 'returned', label: 'till.day.returned', out: true },
  { figure: 'advancesBack', label: 'till.day.advancesBack', out: true },
  { figure: 'expenses', label: 'till.day.expenses', out: true },
]

const ZERO = /^-?0+(\.0+)?$/
/** The same amount the other way; a zero stays a zero. */
const minus = (amount: string) => (ZERO.test(amount) ? amount : amount.startsWith('-') ? amount.slice(1) : `-${amount}`)

/** The cash in each till now, what moved it today, and what was paid out of it this month. */
export function Tills() {
  const intl = useIntl()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const reason = useReason('journal.forbidden')
  const [version, setVersion] = useState(0)
  const [chosen, setChosen] = useState<string | null>(null)
  const [done, setDone] = useState(false)
  const [creating, setCreating] = useState<{ warehouseId?: string; currency: string } | null>(null)
  const [reversing, setReversing] = useState<Expense | null>(null)
  const [keys] = useState(() => new ActionKeys())
  const tills = useRead(`tills:${version}`, listTills)
  const reload = () => setVersion((current) => current + 1)

  function choose(key: string) {
    setDone(false)
    setChosen(key)
  }

  return (
    <section className="records journal tills" aria-busy={tills.loading}>
      <div className="journal-heading">
        <h2>{label('nav.item.tills')}</h2>
      </div>
      {done && (
        <p role="status" className="toast">
          {label('expense.reverse.done')}
        </p>
      )}
      {tills.loading && <Skeleton />}
      {tills.failure !== null && (
        <LoadError
          text={intl.formatMessage(message('journal.error'), { reason: reason(tills.failure) })}
          cause={tills.failure}
          onRetry={tills.retry}
        />
      )}
      {tills.data && (
        <Balances
          list={tills.data}
          chosen={chosen}
          version={version}
          onChoose={choose}
          onExpense={(warehouseId) => {
            setDone(false)
            setCreating({ warehouseId, currency: tills.data!.currency })
          }}
          onReverse={(expense) => {
            setDone(false)
            setReversing(expense)
          }}
        />
      )}
      {creating && (
        <ExpenseDialog
          warehouseId={creating.warehouseId}
          currency={creating.currency}
          keys={keys}
          onChanged={reload}
          onClose={() => setCreating(null)}
        />
      )}
      {reversing && (
        <ReverseExpense
          expense={reversing}
          keys={keys}
          onReversed={() => {
            setReversing(null)
            setDone(true)
            reload()
          }}
          onClose={(stale) => {
            setReversing(null)
            if (stale) reload()
          }}
        />
      )}
    </section>
  )
}

type BalancesProps = {
  list: TillList
  chosen: string | null
  version: number
  onChoose: (key: string) => void
  onExpense: (warehouseId?: string) => void
  onReverse: (expense: Expense) => void
}

function Balances({ list, chosen, version, onChoose, onExpense, onReverse }: BalancesProps) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const nameOf = (till: Till) => till.name ?? label('till.noShop')

  // A member limited to some shops has no figure for the whole company.
  const whole = list.total !== null && list.rows.length !== 1
  const till = list.rows.find((row) => keyOf(row) === chosen) ?? (whole ? undefined : list.rows.at(0))
  if (!till && !whole) return <EmptyState title={label('till.none')} />

  const balance = till ? till.balance : list.total!
  const shops = list.rows.some((row) => row.warehouseId !== null)
  // Nothing new goes into a closed shop's till, and with shops an expense names one.
  const spends = !till || (till.warehouseId === null ? !shops : till.active)

  return (
    <>
      {list.rows.length > 1 && (
        <div className="journal-filters">
          <label className="till-choice">
            {label('expense.shop')}
            <select value={till ? keyOf(till) : ALL} onChange={(event) => onChoose(event.target.value)}>
              {whole && <option value={ALL}>{label('expense.filter.allShops')}</option>}
              {list.rows.map((row) => (
                <option key={keyOf(row)} value={keyOf(row)}>
                  {row.active ? nameOf(row) : intl.formatMessage(message('till.closed'), { name: nameOf(row) })}
                </option>
              ))}
            </select>
          </label>
        </div>
      )}
      <div className="till-card">
        <p className="till-now">
          <span>{label(till ? 'till.inTill' : 'till.inAll')}</span>
          <strong>
            <MoneyText amount={balance} currency={list.currency} />
          </strong>
        </p>
        {spends && (
          <button type="button" className="journal-button primary" onClick={() => onExpense(till?.warehouseId ?? undefined)}>
            {label('expense.create')}
          </button>
        )}
      </div>
      {balance.startsWith('-') && <Banner>{label('till.below')}</Banner>}
      {till?.active && till.startDate === null && <p className="muted">{label('till.notStarted')}</p>}
      {!till && list.bookBalance !== null && list.bookBalance !== list.total && (
        <p className="muted">
          {intl.formatMessage(message('till.books'), { amount: formatMoney(list.bookBalance, list.currency, format) })}
        </p>
      )}
      {!till && list.rows.some((row) => row.hasMoney) && (
        <table className="journal-table" data-cards>
          <thead>
            <tr>
              <th>{label('expense.shop')}</th>
              <th className="amount">{label('till.inTill')}</th>
            </tr>
          </thead>
          <tbody>
            {list.rows
              .filter((row) => row.hasMoney)
              .map((row) => (
                <tr key={keyOf(row)}>
                  <td data-card="title">
                    <button type="button" className="journal-number" onClick={() => onChoose(keyOf(row))}>
                      {nameOf(row)}
                    </button>
                  </td>
                  <td className="amount" data-card="amount" data-label={label('till.inTill')}>
                    <MoneyText amount={row.balance} currency={list.currency} />
                  </td>
                </tr>
              ))}
          </tbody>
        </table>
      )}
      <Today till={till} version={version} onReverse={onReverse} />
    </>
  )
}

/** The day of one till, or of all of them; under one till, what was paid out of it since the first of the month. */
function Today({ till, version, onReverse }: { till?: Till; version: number; onReverse: (expense: Expense) => void }) {
  const intl = useIntl()
  const reason = useReason('journal.forbidden')
  const day = useRead(`day:${till ? keyOf(till) : ALL}:${version}`, (signal) => readTillDay(till && till.warehouseId, signal))

  if (day.loading) return <Skeleton />
  if (!day.data) {
    return (
      <LoadError
        text={intl.formatMessage(message('journal.error'), { reason: reason(day.failure) })}
        cause={day.failure}
        onRetry={day.retry}
      />
    )
  }
  return (
    <>
      <DayLines day={day.data} />
      {till && <MoneyOut till={till} today={day.data.date} version={version} onReverse={onReverse} />}
    </>
  )
}

function DayLines({ day }: { day: TillDay }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  return (
    <>
      <h3>{intl.formatMessage(message('till.day'), { date: formatDate(day.date, format) })}</h3>
      <dl className="till-lines">
        {LINES.map(({ figure, label: name, out }) => (
          <div key={figure}>
            <dt>{label(name)}</dt>
            <dd>
              <MoneyText amount={out ? minus(day[figure]) : day[figure]} currency={day.currency} />
            </dd>
          </div>
        ))}
        <div className="till-lines-now">
          <dt>{label('till.day.now')}</dt>
          <dd>
            <MoneyText amount={day.now} currency={day.currency} />
          </dd>
        </div>
      </dl>
      {day.waiting.count > 0 && (
        <p className="muted">
          {intl.formatMessage(message('till.waiting'), {
            n: day.waiting.count,
            amount: formatMoney(day.waiting.amount, day.currency, format),
          })}
        </p>
      )}
    </>
  )
}

function MoneyOut({ till, today, version, onReverse }: { till: Till; today: string; version: number; onReverse: (expense: Expense) => void }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { user } = useAuth()
  const reason = useReason('journal.forbidden')
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const range = { from: `${today.slice(0, 8)}01`, to: today }
  const out = useRead(`out:${keyOf(till)}:${range.to}:${version}`, (signal) =>
    listExpenses(range, { warehouseId: till.warehouseId ?? '', category: '', method: 'cash' }, signal),
  )
  // Without a shop the list is asked for every shop's.
  const rows = out.data?.rows.filter((expense) => expense.warehouseId === till.warehouseId) ?? []
  const canReverse = can(user, 'payments.reverse')

  return (
    <>
      <h3>{label('till.out')}</h3>
      {out.loading && <Skeleton />}
      {out.failure !== null && (
        <LoadError
          text={intl.formatMessage(message('journal.error'), { reason: reason(out.failure) })}
          cause={out.failure}
          onRetry={out.retry}
        />
      )}
      {out.data && rows.length === 0 && <p className="muted">{label('till.out.none')}</p>}
      {rows.length > 0 && (
        <table className="journal-table" data-cards>
          <thead>
            <tr>
              <th>{label('expense.column.category')}</th>
              <th>{label('journal.column.date')}</th>
              <th className="amount">{label('journal.column.amount')}</th>
              <th>{label('journal.column.status')}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((expense) => (
              <tr key={expense.id}>
                <td data-card="title">{articleName(intl, expense.category, expense.categoryName)}</td>
                <td data-label={label('journal.column.date')}>{formatDate(expense.date, format)}</td>
                <td className="amount" data-card="amount">
                  <MoneyText amount={minus(expense.amount)} currency={expense.currency} />
                </td>
                <td className="state-cell">
                  {canReverse && expense.books === 'posted' && !expense.reversesId && !expense.reversedById ? (
                    <button
                      type="button"
                      className="journal-button"
                      aria-label={`${label('journal.action.reverse')}: ${expense.number}`}
                      onClick={() => onReverse(expense)}
                    >
                      {label('journal.action.reverse')}
                    </button>
                  ) : (
                    <ExpenseState expense={expense} />
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  )
}
