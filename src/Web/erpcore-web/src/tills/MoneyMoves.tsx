import { useState } from 'react'
import { useIntl, type IntlShape } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited } from '../auth/session'
import { LoadError, Skeleton } from '../components/states'
import { ExpenseState } from '../expenses/ExpenseState'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { addDecimals } from '../journal/decimal'
import { periodRange } from '../journal/period'
import { ReverseForm } from '../journal/ReverseForm'
import { useReason } from '../i18n/useProblemTitle'
import { useRead } from '../ledger/useRead'
import type { ActionKeys } from '../sales/actionKeys'
import { listOwnerMoney, listTransfers, reverseOwnerMoney, reverseTransfer, type OwnerMoney, type Till, type Transfer } from './api'
import { OWNER_DID, placeName } from './moveText'
import { opposite } from './TillAfter'

export type Move = ({ kind: 'transfer' } & Transfer) | ({ kind: 'owner' } & OwnerMoney)

const PERIODS = ['thisMonth', 'lastMonth'] as const

/** What happened, in a line: the two places of a move, or what the owner did and where. */
function whatOf(intl: IntlShape, move: Move) {
  if (move.kind === 'owner') {
    const said = [message('ownerMoney.title'), message(OWNER_DID[move.direction])].map((text) => intl.formatMessage(text))
    return [...said, placeName(intl, move.method, move.warehouseId, move.warehouseName)].join(' · ')
  }
  const from = placeName(intl, move.fromMethod, move.fromWarehouseId, move.fromWarehouseName)
  return `${from} → ${placeName(intl, move.toMethod, move.toWarehouseId, move.toWarehouseName)}`
}

/** What a row added to the places `here` picks out, below zero for what it took; `null` when it touched none of them. */
function change(move: Move, here: (method: string, warehouseId: string | null) => boolean): string | null {
  if (move.kind === 'owner') {
    if (!here(move.method, move.warehouseId)) return null
    return move.direction === 'in' ? move.amount : opposite(move.amount)
  }
  const into = here(move.toMethod, move.toWarehouseId)
  const outOf = here(move.fromMethod, move.fromWarehouseId)
  if (into === outOf) return into ? '0' : null
  return into ? move.amount : opposite(move.amount)
}

type Props = {
  /** One till of several; without it every move the member may see. */
  till?: Till
  /** The company's today. */
  today: string
  /** The member sees the whole company: the month's sums for the tills and the bank are true ones. */
  whole: boolean
  currency: string
  version: number
  onReverse: (move: Move) => void
  /** The one day shown at first (a search hit); the months stay a choice away. */
  initialDate?: string
  /** Shows last month at first. */
  lastMonth?: boolean
}

/** The money moved and the owner's money of this month or the last, with what each sum did to the tills and the bank. */
export function MoneyMoves({ till, today, whole, currency, version, onReverse, initialDate, lastMonth }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { user } = useAuth()
  const reason = useReason('journal.forbidden')
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const [period, setPeriod] = useState<(typeof PERIODS)[number] | 'day'>(
    initialDate ? 'day' : lastMonth ? 'lastMonth' : 'thisMonth',
  )
  const range =
    period === 'day'
      ? { from: initialDate ?? null, to: initialDate ?? null }
      : periodRange({ kind: 'preset', preset: period }, today)
  const shop = till?.warehouseId ?? null
  const read = useRead(`moves:${till ? (shop ?? 'none') : 'all'}:${range.from}:${range.to}:${version}`, async (signal) => {
    // One after the other: both wait in the line of large reads, where a company has only a few places (ERPCO-738).
    const transfers = await listTransfers(range, shop, signal)
    const owner = await listOwnerMoney(range, shop, signal)
    return [
      ...transfers.map((row): Move => ({ ...row, kind: 'transfer' })),
      ...owner.map((row): Move => ({ ...row, kind: 'owner' })),
    ].sort((left, right) => right.date.localeCompare(left.date) || right.createdAt.localeCompare(left.createdAt))
  })

  // The cash of no shop has no id to ask by: its rows are picked out of every till's.
  const here = (method: string, warehouseId: string | null) => method === 'cash' && (!till || warehouseId === shop)
  const rows = read.data?.filter((move) => !till || change(move, here) !== null) ?? []
  const sum = (method: 'cash' | 'bank') =>
    addDecimals(['0.00', ...rows.map((move) => change(move, (of) => of === method) ?? '0')]) ?? '0.00'
  // A reverse takes the money back the other way: a member limited to some shops needs both ends among their own tills.
  const own = (method: string, warehouseId: string | null) =>
    !isLimited(user) || (method === 'cash' && warehouseId !== null && (user?.warehouseIds?.includes(warehouseId) ?? false))
  const canReverse = (move: Move) =>
    can(user, 'payments.reverse') &&
    (move.books === 'posted' || move.books === 'none') &&
    !move.reversesId &&
    !move.reversedById &&
    (move.kind === 'owner' || (own(move.fromMethod, move.fromWarehouseId) && own(move.toMethod, move.toWarehouseId)))

  return (
    <>
      <h3>{label('move.list')}</h3>
      <div className="journal-filters">
        <label className="till-choice">
          {label('move.period')}
          <select value={period} onChange={(event) => setPeriod(event.target.value as (typeof PERIODS)[number] | 'day')}>
            {initialDate && <option value="day">{formatDate(initialDate, format)}</option>}
            {PERIODS.map((value) => (
              <option key={value} value={value}>
                {label(`journal.period.${value}`)}
              </option>
            ))}
          </select>
        </label>
      </div>
      {read.loading && <Skeleton />}
      {read.failure !== null && (
        <LoadError
          text={intl.formatMessage(message('journal.error'), { reason: reason(read.failure) })}
          cause={read.failure}
          onRetry={read.retry}
        />
      )}
      {read.data && rows.length === 0 && <p className="muted">{label('move.list.none')}</p>}
      {rows.length > 0 && (
        <table className="journal-table" data-cards>
          <thead>
            <tr>
              <th>{label('move.column.what')}</th>
              <th>{label('journal.column.number')}</th>
              <th>{label('journal.column.date')}</th>
              <th className="amount">{label('journal.column.amount')}</th>
              <th>{label('journal.column.status')}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((move) => (
              <tr key={move.id}>
                <td data-card="title">{whatOf(intl, move)}</td>
                <td data-label={label('journal.column.number')}>{move.number}</td>
                <td data-label={label('journal.column.date')}>{formatDate(move.date, format)}</td>
                <td className="amount" data-card="amount">
                  {/* Under one till, and for the owner's money, the sign says which way it went. */}
                  <MoneyText amount={till || move.kind === 'owner' ? change(move, till ? here : () => true)! : move.amount} currency={move.currency} />
                </td>
                <td className="state-cell">
                  {canReverse(move) ? (
                    <button
                      type="button"
                      className="journal-button"
                      aria-label={`${label('journal.action.cancelRecord')}: ${move.number}`}
                      onClick={() => onReverse(move)}
                    >
                      {label('journal.action.cancelRecord')}
                    </button>
                  ) : (
                    <ExpenseState expense={move} />
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {!till && whole && rows.length > 0 && (
        <dl className="till-lines">
          <div>
            <dt>{label('move.sum.tills')}</dt>
            <dd>
              <MoneyText amount={sum('cash')} currency={currency} />
            </dd>
          </div>
          <div>
            <dt>{label('move.sum.bank')}</dt>
            <dd>
              <MoneyText amount={sum('bank')} currency={currency} />
            </dd>
          </div>
        </dl>
      )}
    </>
  )
}

type ReverseProps = {
  move: Move
  keys: ActionKeys
  onReversed: () => void
  onClose: (stale: boolean) => void
}

/** Takes back a move or a record of the owner's money that was entered by mistake. */
export function ReverseMove({ move, keys, onReversed, onClose }: ReverseProps) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const undo = move.kind === 'transfer' ? reverseTransfer : reverseOwnerMoney
  return (
    <ReverseForm<unknown>
      title="move.reverse.title"
      record={move}
      hint="move.reverse.hint"
      action="journal.action.cancelRecord"
      personalHint="journal.reverse.hintPersonal"
      send={(input, key) => undo(move.id, input, key)}
      keys={keys}
      onReversed={onReversed}
      onClose={onClose}
    >
      <dl className="dialog-summary">
        <div>
          <dt>{label('journal.column.number')}</dt>
          <dd>{move.number}</dd>
        </div>
        <div>
          <dt>{label('move.column.what')}</dt>
          <dd>{whatOf(intl, move)}</dd>
        </div>
        <div>
          <dt>{label('payment.date')}</dt>
          <dd>{formatDate(move.date, format)}</dd>
        </div>
        <div className="dialog-summary-total">
          <dt>{label('payment.amount')}</dt>
          <dd>
            <MoneyText amount={move.amount} currency={move.currency} />
          </dd>
        </div>
      </dl>
    </ReverseForm>
  )
}
