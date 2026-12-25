import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { LoadError } from '../components/states'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { PAGE_SIZE } from '../journal/api'
import { PeriodPopover } from '../journal/JournalFilters'
import { JournalView } from '../journal/JournalView'
import { ALL_TIME, periodRange, THIS_MONTH, type PeriodChoice } from '../journal/period'
import { ReverseForm } from '../journal/ReverseForm'
import { useJournal, useReason } from '../journal/useJournal'
import { useMemberNames } from '../journal/useMemberNames'
import { ActionKeys } from '../sales/actionKeys'
import { listWarehouses, type WarehouseName } from '../sales/api'
import { useCompanyDate } from '../today'
import { listArticles, listExpenses, reverseExpense, type Article, type Expense, type ExpenseFilter, type ExpenseList } from './api'
import { ExpenseDialog } from './ExpenseDialog'
import { expenseColumns } from './expenseColumns'
import { articleName, PAID_FROM } from './expenseText'
import { ExpenseTotals } from './ExpenseTotals'

const NO_FILTER: ExpenseFilter = { warehouseId: '', category: '', method: '' }

/** What the company spent: the list with its totals, recording an expense, and taking a wrong one back. */
export function ExpensesJournal({ userId }: { userId?: string }) {
  const intl = useIntl()
  const { user } = useAuth()
  const members = useMemberNames(can(user, 'identity.members.read'))
  const reason = useReason('journal.forbidden')
  // "This month" has no bounds until the company's date is known: the list waits for it instead of asking for every year.
  const { today, error: dateError, retry } = useCompanyDate()
  const [period, setPeriod] = useState<PeriodChoice>(THIS_MONTH)
  const label = (key: MessageKey) => intl.formatMessage(message(key))

  if (!today && period.kind === 'preset') {
    return (
      <section className="records journal" aria-busy={!dateError}>
        <div className="journal-heading">
          <h2>{label('nav.item.expenses')}</h2>
        </div>
        {dateError ? (
          <LoadError
            text={intl.formatMessage(message('journal.error'), { reason: reason(dateError) })}
            cause={dateError}
            onRetry={retry}
          />
        ) : (
          <p className="muted" role="status">
            {label('sales.list.loading')}
          </p>
        )}
      </section>
    )
  }
  return (
    <Entries
      userId={userId}
      members={members}
      canReverse={can(user, 'payments.out') && can(user, 'payments.reverse')}
      today={today}
      period={period}
      onPeriod={setPeriod}
    />
  )
}

type EntriesProps = {
  userId?: string
  members: ReadonlyMap<string, string>
  canReverse: boolean
  today: string
  period: PeriodChoice
  onPeriod: (period: PeriodChoice) => void
}

function Entries({ userId, members, canReverse, today, period, onPeriod }: EntriesProps) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const range = periodRange(period, today)
  const [filter, setFilter] = useState(NO_FILTER)
  const [shops, setShops] = useState<readonly WarehouseName[]>([])
  const [articles, setArticles] = useState<readonly Article[]>([])
  const [answer, setAnswer] = useState<ExpenseList | null>(null)
  const [page, setPage] = useState(0)
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [creating, setCreating] = useState(false)
  const [reversing, setReversing] = useState<Expense | null>(null)
  const [keys] = useState(() => new ActionKeys())
  const [done, setDone] = useState(false)
  // The row an undo added: once the list has it, its page is shown.
  const [follow, setFollow] = useState<string | null>(null)

  useEffect(() => {
    const abort = new AbortController()
    // Without these two the filters stay away; the list itself still reads.
    listWarehouses(abort.signal).then(
      (list) => !abort.signal.aborted && setShops(list),
      () => undefined,
    )
    listArticles(abort.signal).then(
      (list) => !abort.signal.aborted && setArticles(list),
      () => undefined,
    )
    return () => abort.abort()
  }, [])

  const journal = useJournal<Expense>(
    JSON.stringify({ range, filter }),
    async (_cursor, signal) => {
      const list = await listExpenses(range, filter, signal)
      if (!signal.aborted) setAnswer(list)
      return { rows: list.rows, next: null }
    },
    'journal.forbidden',
  )
  const followed = follow ? journal.rows.findIndex((expense) => expense.id === follow) : -1
  if (followed >= 0) {
    setPage(Math.floor(followed / PAGE_SIZE))
    setFollow(null)
  }
  const offset = page * PAGE_SIZE
  const rows = journal.rows.slice(offset, offset + PAGE_SIZE)
  // Only a row on screen can be acted on.
  const selected = rows.find((expense) => expense.id === selectedId)
  const offReason: MessageKey | null = !selected
    ? 'journal.reason.select'
    : selected.reversesId
      ? 'refusal.payments.not_reversible'
      : selected.reversedById
        ? 'refusal.payments.already_reversed'
        : selected.books !== 'posted'
          ? 'refusal.payments.original_not_booked'
          : null

  function restart() {
    setPage(0)
    setFollow(null)
  }

  function change(patch: Partial<ExpenseFilter>) {
    restart()
    setFilter((current) => ({ ...current, ...patch }))
  }

  return (
    <>
      <JournalView
        title="nav.item.expenses"
        count="journal.count.records"
        // Every expense of the period is here, so the count is exact.
        seen={String(journal.rows.length)}
        actions={{
          create: {
            kind: 'live',
            label: 'expense.create',
            onClick: () => {
              setDone(false)
              setCreating(true)
            },
          },
          ...(canReverse && {
            reverse: offReason
              ? { kind: 'off' as const, reason: label(offReason) }
              : {
                  kind: 'live' as const,
                  onClick: () => {
                    setDone(false)
                    setReversing(selected!)
                  },
                },
          }),
        }}
        selected={selected?.number}
        selection={
          canReverse
            ? {
                key: selected?.id ?? null,
                onSelect: (expense) => {
                  if (expense.id === selectedId) return
                  setSelectedId(expense.id)
                  setDone(false)
                },
                // An expense has no screen of its own to open.
                onOpen: () => undefined,
              }
            : undefined
        }
        notice={
          <>
            {done && (
              <p role="status" className="toast">
                {label('expense.reverse.done')}
              </p>
            )}
            {answer && !journal.loading && journal.rows.length > 0 && <ExpenseTotals list={answer} />}
          </>
        }
        filters={
          <>
            <PeriodPopover
              value={period}
              onChange={(value) => {
                restart()
                onPeriod(value)
              }}
            />
            {shops.length > 1 && (
              <select
                aria-label={label('expense.shop')}
                value={filter.warehouseId}
                onChange={(event) => change({ warehouseId: event.target.value })}
              >
                <option value="">{label('expense.filter.allShops')}</option>
                {shops.map((shop) => (
                  <option key={shop.id} value={shop.id}>
                    {shop.name}
                  </option>
                ))}
              </select>
            )}
            <select
              aria-label={label('expense.column.category')}
              value={filter.category}
              onChange={(event) => change({ category: event.target.value })}
            >
              <option value="">{label('expense.filter.allCategories')}</option>
              {articles.map((article) => (
                <option key={article.code} value={article.code}>
                  {articleName(intl, article.code, article.name)}
                </option>
              ))}
            </select>
            <select
              aria-label={label('expense.from')}
              value={filter.method}
              onChange={(event) => change({ method: event.target.value as ExpenseFilter['method'] })}
            >
              <option value="">{label('expense.filter.anySource')}</option>
              <option value="cash">{label(PAID_FROM.cash)}</option>
              <option value="bank">{label(PAID_FROM.bank)}</option>
            </select>
          </>
        }
        columns={expenseColumns(intl, format, { userId, members })}
        rows={rows}
        rowKey={(expense) => expense.id}
        loading={journal.loading}
        error={journal.error}
        cause={journal.cause}
        onRetry={journal.reload}
        pager={
          journal.rows.length > PAGE_SIZE
            ? {
                range: `${offset + 1}–${offset + rows.length}`,
                hasPrev: page > 0,
                hasNext: offset + rows.length < journal.rows.length,
                onPrev: () => setPage(page - 1),
                onNext: () => setPage(page + 1),
              }
            : undefined
        }
        filtered={range.from !== null || range.to !== null || Object.values(filter).some(Boolean)}
        onClear={() => {
          change(NO_FILTER)
          onPeriod(ALL_TIME)
        }}
      />
      {creating && (
        <ExpenseDialog
          warehouseId={filter.warehouseId || undefined}
          currency={answer?.currency}
          keys={keys}
          onChanged={() => {
            restart()
            journal.reload()
          }}
          onClose={() => setCreating(false)}
        />
      )}
      {reversing && (
        <ReverseForm
          title="expense.reverse.title"
          record={reversing}
          hint="expense.reverse.hint"
          personalHint="journal.reverse.hintPersonal"
          send={(input, key) => reverseExpense(reversing.id, input, key)}
          keys={keys}
          onReversed={(undo) => {
            setReversing(null)
            setSelectedId(undo.id)
            setFollow(undo.id)
            setDone(true)
            journal.reload()
          }}
          onClose={(stale) => {
            setReversing(null)
            if (stale) journal.reload()
          }}
        >
          <dl className="dialog-summary">
            <div>
              <dt>{label('expense.column.number')}</dt>
              <dd>{reversing.number}</dd>
            </div>
            <div>
              <dt>{label('expense.column.category')}</dt>
              <dd>{articleName(intl, reversing.category, reversing.categoryName)}</dd>
            </div>
            <div>
              <dt>{label('payment.date')}</dt>
              <dd>{formatDate(reversing.date, format)}</dd>
            </div>
            <div>
              <dt>{label('expense.from')}</dt>
              <dd>{[label(PAID_FROM[reversing.method]), reversing.warehouseName].filter(Boolean).join(' · ')}</dd>
            </div>
            <div className="dialog-summary-total">
              <dt>{label('payment.amount')}</dt>
              <dd>
                <MoneyText amount={reversing.amount} currency={reversing.currency} />
              </dd>
            </div>
          </dl>
        </ReverseForm>
      )}
    </>
  )
}
