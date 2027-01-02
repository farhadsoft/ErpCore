import { Fragment, useEffect, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited, ownWarehouses } from '../auth/session'
import { EmptyState, LoadError, NoPermission, Skeleton } from '../components/states'
import { usePhone } from '../components/usePhone'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatTime } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { useRead } from '../ledger/useRead'
import { listWarehouses, type WarehouseName } from '../sales/api'
import { listTills } from '../tills/api'
import type { CountedTill } from '../tills/TillCount'
import { lastTill, rememberTill } from '../tills/lastTill'
import { useCompanyToday } from '../today'
import {
  PAGE_SIZE,
  getDayTotals,
  listPayments,
  type DayRow,
  type DayTotals,
  type MoneyFigures,
  type Payment,
} from './api'
import { AllTills } from './AllTills'
import { DayPicker } from './DayPicker'
import { amountsOf, COLUMNS, isZero, METHODS, sumOf, type Amounts } from './dayFigures'
import { DayPrint } from './DayPrint'
import { OrderAmounts } from './OrderAmounts'
import { Pager } from './Pager'
import { PaymentEntry } from './PaymentEntry'
import { PAYMENT_METHODS } from './paymentText'
import { ShopDay } from './ShopDay'
import { useJournal } from './useJournal'
import { UnpaidRetailSummary } from './UnpaidRetailSummary'
import { useMoneyDocuments } from './useMoneyDocuments'
import { useUnpaidRetail } from './useUnpaidRetail'

/** The date and the till asked for. An empty date is the company's today, an empty till every one of them. */
export type DayChoice = { date: string; warehouseId: string }

/** The methods a person moved money by: an undo counts even when it and its row add up to nothing. */
const used = (figures: MoneyFigures) =>
  METHODS.filter((method) => !isZero(figures[method].in) || !isZero(figures[method].back) || figures[method].undone.count > 0)

/** What the payment list knows about a row and the day total does not. */
type Marks = ReadonlyMap<string, Pick<Payment, 'reason' | 'reversedById'>>

type Loaded = { totals: DayTotals; marks: Marks }

type Props = {
  userId?: string
  /** Emails by user id; empty for a user who may not read them. */
  recorders: ReadonlyMap<string, string>
  choice: DayChoice
  onChoose: (choice: DayChoice) => void
  /** Opens an order; left out for someone who may not read orders. */
  onOpenOrder?: (id: string) => void
  /** Opens the count of a till's cash. */
  onCount: (till: CountedTill) => void
}

/**
 * The money recorded for one date, by method, by person and till, and row by row. Every figure is the server's; only the
 * "Total" lines are added here. It is not the cash in the drawer, and the line under the filters says so.
 */
export function DayTotal({ userId, recorders, choice, onChoose, onOpenOrder, onCount }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const t = (key: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(key), values)
  const missing = t('sales.missing')

  const { user } = useAuth()
  // A member limited to shops reads one of their own, never all of them together (decision 183).
  const limited = isLimited(user)
  const mine = user?.warehouseIds ?? []
  const asked = !limited || mine.includes(choice.warehouseId) ? choice.warehouseId : (mine[0] ?? '')

  // Null until read: a company without warehouses has one till to count, a list that cannot be read offers none.
  const [read, setTills] = useState<readonly WarehouseName[] | null>(null)
  const tills = ownWarehouses(user, read ?? [])
  // With one warehouse there is nothing to choose: the day total is that warehouse's (ERPCO-940). A till remembered on this
  // device that is no longer listed gives way to all of them.
  const warehouseId = tills.length === 1 ? tills[0].id : tills.length === 0 || tills.some((till) => till.id === asked) ? asked : ''
  const choose = (next: string) => {
    rememberTill(user, next)
    onChoose({ ...choice, warehouseId: next })
  }
  useEffect(() => {
    const abort = new AbortController()
    listWarehouses(abort.signal).then(
      (list) => !abort.signal.aborted && setTills(list),
      // Not this user's to read: there is then no till to choose or to name.
      () => undefined,
    )
    return () => abort.abort()
  }, [])
  const tillName = (id: string | null) => tills.find((till) => till.id === id)?.name ?? missing
  // With one warehouse the money recorded is still read without naming it: a row that names none (a bank payment of an old
  // debt, or on an invoice without a warehouse) would drop out. A limited member must name one, or the server refuses.
  const moneyOf = !limited && tills.length === 1 ? '' : warehouseId
  const who = (createdBy: string | null) =>
    !createdBy ? missing : createdBy === userId ? t('journal.recordedByYou') : (recorders.get(createdBy) ?? missing)

  const journal = useJournal<Loaded>(
    JSON.stringify([choice.date, moneyOf]),
    async (_cursor, signal) => {
      const totals = await getDayTotals(choice.date, moneyOf, signal)
      // The reason of an undo and the mark on an undone row. Without them the rows still say what they are.
      const listed = totals.rows.length
        ? await listPayments({ from: totals.date, to: totals.date }, signal).then(
            (page) => page.rows,
            () => [],
          )
        : []
      return { rows: [{ totals, marks: new Map(listed.map((payment) => [payment.id, payment])) }], next: null }
    },
    'journal.forbidden',
  )
  const loaded = journal.rows[0]
  // What owes now, not what was recorded on the date: it is shown whatever date is picked.
  const unpaid = useUnpaidRetail(warehouseId)
  const date = choice.date || (loaded?.totals.date ?? '')
  const today = useCompanyToday()
  const isToday = !choice.date || choice.date === today
  // The sheet is of one till; a company with one shop has no till to choose.
  const shop = tills.find((till) => till.id === warehouseId) ?? null

  const phone = usePhone()
  const reason = useReason('journal.forbidden')
  const paysOut = can(user, 'payments.out')
  // The balances: every till's when all are shown, and whether the chosen one has its opening cash entered.
  const balances = useRead(paysOut && isToday && tills.length > 0 ? `day-tills:${warehouseId}` : null, listTills)
  const own = balances.data?.rows?.find((row) => row.warehouseId === warehouseId)
  const allTills = !warehouseId && !limited && paysOut && isToday && tills.length > 1
  // On a phone the money recorded folds away once the screen opens on what should be in a till.
  const folded = phone && (allTills || (!!warehouseId && isToday && (limited || paysOut)))
  /** Counts the presses, so each one reads the day anew; the sheet asked for goes when another day or till is chosen. */
  const [print, setPrint] = useState<{ of: string; press: number } | null>(null)
  const paper = JSON.stringify([choice.date, warehouseId])
  // In the drawing's words: nothing "failed to load" for a member who may not read it.
  if (journal.cause instanceof ForbiddenError) return <NoPermission text={t('journal.forbidden')} onRetry={journal.reload} />

  // The cash is counted in one till, today; a closed shop's till is not counted.
  const counts = isToday && can(user, 'payments.write')
  const noShops = read?.length === 0 && !limited
  const count = (currency: string) => onCount({ warehouseId: shop?.id ?? null, name: shop?.name ?? null, currency })

  const printButton = user && tills.length > 0 && (
    <button
      type="button"
      className="journal-button day-print-button"
      onClick={() => setPrint((last) => ({ of: paper, press: (last?.press ?? 0) + 1 }))}
    >
      {t('reports.print')}
    </button>
  )
  const printing =
    user &&
    print?.of === paper &&
    (shop ? (
      <DayPrint key={print.press} user={user} shop={shop} date={choice.date} today={today} onDone={() => setPrint(null)} />
    ) : (
      <p role="status">{t('dayTotal.print.chooseTill')}</p>
    ))
  const moneyHeading = isToday ? t('dayTotal.money.today') : t('dayTotal.money.date', { date: formatDate(choice.date, format) })

  return (
    <div className="journal-panel day-total" aria-busy={journal.loading}>
      <div className="journal-filters day-filters">
        <DayPicker date={date} onChoose={(next) => onChoose({ ...choice, date: next })} />
        {limited && tills.length === 1 && <span>{t('dayTotal.ownTill', { name: tills[0].name })}</span>}
        {tills.length > 1 && (
          <label className="day-till">
            {t('payment.till')}
            <select value={warehouseId} onChange={(event) => choose(event.target.value)}>
              {!limited && <option value="">{t('journal.filter.warehouseAll')}</option>}
              {tills.map((till) => (
                <option key={till.id} value={till.id}>
                  {till.name}
                </option>
              ))}
            </select>
          </label>
        )}
        {!phone && printButton}
      </div>
      {!phone && printing}
      {phone && tills.length > 1 && warehouseId && lastTill(user) === warehouseId && (
        <p className="day-note day-aside">{t('dayTotal.lastTill')}</p>
      )}
      {allTills && balances.data?.rows && <AllTills list={balances.data} phone={phone} onChoose={choose} />}
      {allTills && balances.failure !== null && (
        <LoadError
          text={t('journal.error', { reason: reason(balances.failure) })}
          cause={balances.failure}
          onRetry={balances.retry}
        />
      )}
      {unpaid && <UnpaidRetailSummary state={unpaid} anyDate />}
      {warehouseId && (
        <ShopDay
          warehouseId={warehouseId}
          date={choice.date}
          lead={phone}
          notStarted={!!own?.active && own.startDate === null}
          onPaid={journal.reload}
          onCount={counts && shop && shop.isActive !== false ? count : undefined}
          currency={loaded?.totals.currency}
        />
      )}
      {counts && noShops && loaded && (
        <p className="day-count">
          <button type="button" className="journal-button" onClick={() => count(loaded.totals.currency)}>
            {t('tillCount.title')}
          </button>
        </p>
      )}
      {journal.error && <LoadError text={journal.error} cause={journal.cause} onRetry={journal.reload} />}
      <Money heading={moneyHeading} folded={folded}>
        <p className="day-note">
          {!warehouseId && <strong>{t('dayTotal.allTills')} </strong>}
          {t('dayTotal.note')}
        </p>
        {journal.loading && <Skeleton />}
        {loaded && <Figures loaded={loaded} who={who} tillName={tillName} allTills={!warehouseId} />}
        {loaded && loaded.totals.paidFromAdvances.orders.length + loaded.totals.paidFromAdvances.openingAdvances.length > 0 && (
          <>
            <h3 className="day-heading">{t('dayTotal.advances.title')}</h3>
            <p className="day-note day-aside">{t('dayTotal.advances.note')}</p>
            <OrderAmounts
              name={t('dayTotal.advances.title')}
              amountLabel="journal.column.amount"
              orders={loaded.totals.paidFromAdvances.orders}
              oldAdvances={loaded.totals.paidFromAdvances.openingAdvances}
              total={loaded.totals.paidFromAdvances.total}
              currency={loaded.totals.currency}
              onOpenOrder={onOpenOrder}
            />
          </>
        )}
        {loaded && loaded.totals.rows.length === 0 && <EmptyState title={t('dayTotal.empty')} />}
        {loaded && loaded.totals.rows.length > 0 && (
          <Entries
            key={`rows:${choice.date}:${warehouseId}`}
            heading={t('dayTotal.entriesDated', { date: formatDate(loaded.totals.date, format) })}
            rows={loaded.totals.rows}
            currency={loaded.totals.currency}
            marks={loaded.marks}
            who={who}
            tillName={warehouseId ? undefined : tillName}
          />
        )}
        {loaded && loaded.totals.otherDate.length > 0 && (
          <Entries
            key={`other:${choice.date}:${warehouseId}`}
            heading={t('dayTotal.otherDateTitle', { date: formatDate(loaded.totals.date, format) })}
            rows={loaded.totals.otherDate}
            currency={loaded.totals.currency}
            marks={loaded.marks}
            who={who}
            tillName={warehouseId ? undefined : tillName}
            dated
          />
        )}
      </Money>
      {phone && printButton}
      {phone && printing}
    </div>
  )
}

/** The money recorded for the date: under its heading, or folded behind it. */
function Money({ heading, folded, children }: { heading: string; folded: boolean; children: ReactNode }) {
  return folded ? (
    <details className="day-money">
      <summary>{heading}</summary>
      {children}
    </details>
  ) : (
    <>
      <h3 className="day-heading">{heading}</h3>
      {children}
    </>
  )
}

/** The four figures of one line. */
function FigureCells({ amounts, currency }: { amounts: Amounts; currency: string }) {
  const intl = useIntl()
  return COLUMNS.map(([column, label]) => {
    const amount = amounts[column]
    return (
      // Not `data-label`: the journal's own card rules would lay these four out as a list of named values.
      <td key={column} className="amount" data-figure={column} data-caption={intl.formatMessage(message(label))}>
        {amount === null ? intl.formatMessage(message('sales.missing')) : <MoneyText amount={amount} currency={currency} />}
      </td>
    )
  })
}

/** The totals by method and, when money moved, by person and till. */
function Figures({
  loaded,
  who,
  tillName,
  allTills,
}: {
  loaded: Loaded
  who: (createdBy: string | null) => string
  tillName: (id: string | null) => string
  allTills: boolean
}) {
  const intl = useIntl()
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const { totals } = loaded
  const { currency } = totals
  const headings = COLUMNS.map(([column, label]) => (
    <th key={column} scope="col" className="amount">
      {t(label)}
    </th>
  ))

  return (
    <>
      <table className="journal-table day-figures" data-cards>
        <thead>
          <tr>
            <th scope="col">
              <span className="visually-hidden">{t('journal.column.method')}</span>
            </th>
            {headings}
          </tr>
        </thead>
        <tbody>
          {METHODS.map((method) => (
            <tr key={method}>
              <th scope="row">{t(PAYMENT_METHODS[method])}</th>
              <FigureCells amounts={amountsOf(totals[method])} currency={currency} />
            </tr>
          ))}
        </tbody>
        <tfoot>
          <tr>
            <th scope="row">{t('dayTotal.total')}</th>
            <FigureCells amounts={sumOf(METHODS.map((method) => totals[method]))} currency={currency} />
          </tr>
        </tfoot>
      </table>
      {totals.people.length > 0 && (
        <>
          <h3 className="day-heading">{t('dayTotal.byPerson')}</h3>
          <table className="journal-table day-figures day-people" data-cards>
            <thead>
              <tr>
                <th scope="col">{t('journal.column.recordedBy')}</th>
                <th scope="col">{t('payment.till')}</th>
                <th scope="col">{t('journal.column.method')}</th>
                {headings}
              </tr>
            </thead>
            {totals.people.map((person) => {
              const methods = used(person)
              const span = methods.length + (methods.length > 1 ? 1 : 0)
              const till = person.warehouseId || allTills ? tillName(person.warehouseId) : ''
              return (
                <tbody key={`${person.createdBy}:${person.warehouseId}`}>
                  {methods.map((method, index) => (
                    <tr key={method}>
                      {index === 0 && (
                        <Fragment>
                          <th scope="rowgroup" rowSpan={span} data-part="who">
                            {who(person.createdBy)}
                          </th>
                          <td rowSpan={span} data-part="till">
                            {till}
                          </td>
                        </Fragment>
                      )}
                      <th scope="row" data-part="method">
                        {t(PAYMENT_METHODS[method])}
                      </th>
                      <FigureCells amounts={amountsOf(person[method])} currency={currency} />
                    </tr>
                  ))}
                  {methods.length > 1 && (
                    <tr className="day-subtotal">
                      <th scope="row" data-part="method">
                        {t('dayTotal.total')}
                      </th>
                      <FigureCells amounts={sumOf(methods.map((method) => person[method]))} currency={currency} />
                    </tr>
                  )}
                </tbody>
              )
            })}
          </table>
        </>
      )}
    </>
  )
}

/** The rows themselves, a page at a time: each row's document is read when it first shows. */
function Entries({
  heading,
  rows,
  currency,
  marks,
  who,
  tillName,
  dated = false,
}: {
  heading: string
  rows: readonly DayRow[]
  currency: string
  marks: Marks
  who: (createdBy: string | null) => string
  /** Left out when one till is chosen: every row would say the same. */
  tillName?: (id: string | null) => string
  /** The rows carry their own date, another than the screen's. */
  dated?: boolean
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const missing = t('sales.missing')
  const [wanted, setPage] = useState(0)
  // The list may have shrunk under a page that was open.
  const page = Math.min(wanted, Math.max(0, Math.ceil(rows.length / PAGE_SIZE) - 1))
  const offset = page * PAGE_SIZE
  const shown = rows.slice(offset, offset + PAGE_SIZE)
  const documentOf = useMoneyDocuments(shown)
  const label = (key: MessageKey) => ({ 'data-label': t(key) })
  const plain = (key: MessageKey, text: string) => (
    <td {...label(key)} data-empty={text === missing || undefined}>
      {text}
    </td>
  )

  return (
    <>
      <h3 className="day-heading">{heading}</h3>
      <table className="journal-table" data-cards aria-label={heading}>
        <thead>
          <tr>
            <th scope="col">{t('dayTotal.recordedAt')}</th>
            {dated && <th scope="col">{t('journal.column.date')}</th>}
            <th scope="col">{t('journal.column.entry')}</th>
            <th scope="col">{t('journal.column.document')}</th>
            <th scope="col">{t('journal.column.customer')}</th>
            {tillName && <th scope="col">{t('payment.till')}</th>}
            <th scope="col">{t('journal.column.method')}</th>
            <th scope="col" className="amount">
              {t('journal.column.amount')}
            </th>
            <th scope="col">{t('journal.column.recordedBy')}</th>
          </tr>
        </thead>
        <tbody>
          {shown.map((row) => (
            <tr key={row.id}>
              <td data-card="title" {...label('dayTotal.recordedAt')}>
                {formatTime(row.createdAt, format)}
              </td>
              {dated && (
                <td {...label('journal.column.date')}>
                  {formatDate(row.date, format)}
                  <span className="tag other-date">{t('dayTotal.otherDate')}</span>
                </td>
              )}
              <td {...label('journal.column.entry')}>
                <PaymentEntry payment={{ ...marks.get(row.id), kind: row.kind, reversesId: row.reversesId }} />
              </td>
              {plain('journal.column.document', documentOf(row).number ?? missing)}
              {plain('journal.column.customer', documentOf(row).customer ?? missing)}
              {tillName && plain('payment.till', tillName(row.warehouseId))}
              <td {...label('journal.column.method')}>{t(PAYMENT_METHODS[row.method])}</td>
              <td className="amount" data-card="amount" {...label('journal.column.amount')}>
                <MoneyText amount={row.amount} currency={currency} />
              </td>
              {plain('journal.column.recordedBy', who(row.createdBy))}
            </tr>
          ))}
        </tbody>
      </table>
      {rows.length > PAGE_SIZE && (
        <div className="journal-foot">
          <Pager
            range={`${offset + 1}–${offset + shown.length}`}
            hasPrev={page > 0}
            hasNext={offset + shown.length < rows.length}
            onPrev={() => setPage(page - 1)}
            onNext={() => setPage(page + 1)}
          />
        </div>
      )}
    </>
  )
}
