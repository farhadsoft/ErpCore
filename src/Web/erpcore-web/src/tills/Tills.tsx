import { useState, type ReactNode } from 'react'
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
import { MoneyMoves, ReverseMove, type Move } from './MoneyMoves'
import { MoveMoneyDialog } from './MoveMoneyDialog'
import { OwnerMoneyDialog } from './OwnerMoneyDialog'
import { opposite as minus } from './TillAfter'

const ALL = 'all'
/** The cash of no shop, among the shops' ids. */
const NO_SHOP = 'none'
const keyOf = (till: Till) => till.warehouseId ?? NO_SHOP

/** What the till did today, in the order it is added up; those marked `out` went out, and the last two have a sign of their own. */
const LINES: readonly { figure: 'start' | 'sales' | 'advancesIn' | 'returned' | 'advancesBack' | 'expenses' | 'supplierPayments' | 'transfers' | 'ownerMoney'; label: MessageKey; out?: true }[] = [
  { figure: 'start', label: 'till.day.start' },
  { figure: 'sales', label: 'till.day.sales' },
  { figure: 'advancesIn', label: 'till.day.advancesIn' },
  { figure: 'returned', label: 'till.day.returned', out: true },
  { figure: 'advancesBack', label: 'till.day.advancesBack', out: true },
  { figure: 'expenses', label: 'till.day.expenses', out: true },
  { figure: 'supplierPayments', label: 'till.day.supplierPayments', out: true },
  { figure: 'transfers', label: 'till.day.transfers' },
  { figure: 'ownerMoney', label: 'till.day.ownerMoney' },
]

/** The cash in each till now, what moved it today, what was paid out of it and the money moved. */
export function Tills({ initialDate }: { initialDate?: string }) {
  const intl = useIntl()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const reason = useReason('journal.forbidden')
  const [version, setVersion] = useState(0)
  const [chosen, setChosen] = useState<string | null>(null)
  const [done, setDone] = useState<MessageKey | null>(null)
  /** The window on moving money or on the owner's money, and the till it starts at. */
  const [moving, setMoving] = useState<{ window: 'move' | 'owner'; tillId?: string | null; currency: string } | null>(null)
  const [undoing, setUndoing] = useState<Move | null>(null)
  const [creating, setCreating] = useState<{ warehouseId?: string; currency: string } | null>(null)
  const [reversing, setReversing] = useState<Expense | null>(null)
  const [keys] = useState(() => new ActionKeys())
  const tills = useRead(`tills:${version}`, listTills)
  const reload = () => setVersion((current) => current + 1)

  function choose(key: string) {
    setDone(null)
    setChosen(key)
  }

  return (
    <section className="records journal tills" aria-busy={tills.loading}>
      <div className="journal-heading">
        <h2>{label('nav.item.tills')}</h2>
      </div>
      {done && (
        <p role="status" className="toast">
          {label(done)}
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
          initialDate={initialDate}
          list={tills.data}
          chosen={chosen}
          version={version}
          onChoose={choose}
          onExpense={(warehouseId) => {
            setDone(null)
            setCreating({ warehouseId, currency: tills.data!.currency })
          }}
          onReverse={(expense) => {
            setDone(null)
            setReversing(expense)
          }}
          onMoving={(window, tillId) => {
            setDone(null)
            setMoving({ window, tillId, currency: tills.data!.currency })
          }}
          onUndo={(move) => {
            setDone(null)
            setUndoing(move)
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
            setDone('expense.reverse.done')
            reload()
          }}
          onClose={(stale) => {
            setReversing(null)
            if (stale) reload()
          }}
        />
      )}
      {moving?.window === 'move' && (
        <MoveMoneyDialog
          tillId={moving.tillId}
          tills={tills.data?.rows ?? []}
          currency={moving.currency}
          keys={keys}
          onChanged={reload}
          onClose={() => setMoving(null)}
        />
      )}
      {moving?.window === 'owner' && (
        <OwnerMoneyDialog
          tillId={moving.tillId}
          tills={tills.data?.rows ?? []}
          currency={moving.currency}
          keys={keys}
          onChanged={reload}
          onClose={() => setMoving(null)}
        />
      )}
      {undoing && (
        <ReverseMove
          move={undoing}
          keys={keys}
          onReversed={() => {
            setUndoing(null)
            setDone('journal.reverse.done')
            reload()
          }}
          onClose={(stale) => {
            setUndoing(null)
            if (stale) reload()
          }}
        />
      )}
    </section>
  )
}

type BalancesProps = {
  /** The day the money moved shows at first (a search hit). */
  initialDate?: string
  list: TillList
  chosen: string | null
  version: number
  onChoose: (key: string) => void
  onExpense: (warehouseId?: string) => void
  onReverse: (expense: Expense) => void
  onMoving: (window: 'move' | 'owner', tillId?: string | null) => void
  onUndo: (move: Move) => void
}

function Balances({ initialDate, list, chosen, version, onChoose, onExpense, onReverse, onMoving, onUndo }: BalancesProps) {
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
  // Nothing new goes into a closed shop's till, and with shops an expense and the owner's money name one.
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
        <div className="till-actions">
          {spends && (
            <button type="button" className="journal-button primary" onClick={() => onExpense(till?.warehouseId ?? undefined)}>
              {label('expense.create')}
            </button>
          )}
          <button type="button" className="journal-button" onClick={() => onMoving('move', till && till.warehouseId)}>
            {label('move.title')}
          </button>
          {/* The window would fall back to another shop's till where this one takes nothing new. */}
          {spends && (
            <button type="button" className="journal-button" onClick={() => onMoving('owner', till && till.warehouseId)}>
              {label('ownerMoney.title')}
            </button>
          )}
        </div>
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
      <Today till={till} version={version} onReverse={onReverse}>
        {(today) => (
          // One till of one is the whole company: its list keeps the bank's rows too.
          <MoneyMoves
            initialDate={initialDate}
            // A search hit names no till: until one is chosen, its day shows every move the member may see.
            till={list.rows.length > 1 && !(initialDate && chosen === null) ? till : undefined}
            today={today}
            whole={list.total !== null}
            currency={list.currency}
            version={version}
            onReverse={onUndo}
          />
        )}
      </Today>
    </>
  )
}

type TodayProps = { till?: Till; version: number; onReverse: (expense: Expense) => void; children: (today: string) => ReactNode }

/** The day of one till, or of all of them; under one till, what was paid out of it since the first of the month. */
function Today({ till, version, onReverse, children }: TodayProps) {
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
      {children(day.data.date)}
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
