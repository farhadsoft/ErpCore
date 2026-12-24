import { Fragment, useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { ChevronLeft, ChevronRight } from '../components/icons'
import { EmptyState, LoadError, NoPermission, Skeleton } from '../components/states'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatTime } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { listWarehouses, type WarehouseName } from '../sales/api'
import {
  PAGE_SIZE,
  getDayTotals,
  listPayments,
  type DayRow,
  type DayTotals,
  type MethodFigures,
  type MoneyFigures,
  type Payment,
} from './api'
import { addDecimals } from './decimal'
import { Pager } from './Pager'
import { PaymentEntry } from './PaymentEntry'
import { PAYMENT_METHODS } from './paymentText'
import { useInvoiceRefs } from './useInvoiceRefs'
import { useJournal } from './useJournal'

/** The date and the till asked for. An empty date is the company's today, an empty till every one of them. */
export type DayChoice = { date: string; warehouseId: string }

/** The dates the server answers (`payments.date_invalid` outside them). */
const FIRST = '2000-01-01'
const LAST = '2100-12-31'

const METHODS = ['cash', 'card', 'bank'] as const

const COLUMNS = [
  ['in', 'dayTotal.moneyIn'],
  ['back', 'dayTotal.returned'],
  ['undone', 'dayTotal.undone'],
  ['result', 'dayTotal.result'],
] as const

type Amounts = Record<(typeof COLUMNS)[number][0], string | null>

const amountsOf = (figures: MethodFigures): Amounts => ({
  in: figures.in,
  back: figures.back,
  undone: figures.undone.amount,
  result: figures.result,
})

const sumOf = (figures: readonly MethodFigures[]): Amounts => ({
  in: addDecimals(figures.map((each) => each.in)),
  back: addDecimals(figures.map((each) => each.back)),
  undone: addDecimals(figures.map((each) => each.undone.amount)),
  result: addDecimals(figures.map((each) => each.result)),
})

const isZero = (amount: string) => /^-?[0.]+$/.test(amount)

/** The methods a person moved money by: an undo counts even when it and its row add up to nothing. */
const used = (figures: MoneyFigures) =>
  METHODS.filter((method) => !isZero(figures[method].in) || !isZero(figures[method].back) || figures[method].undone.count > 0)

/** The day after or before a wire date; no time zone is involved. */
function shift(date: string, days: number): string {
  const [year, month, day] = date.split('-').map(Number)
  return new Date(Date.UTC(year, month - 1, day + days)).toISOString().slice(0, 10)
}

/** What the payment list knows about a row and the day total does not. */
type Marks = ReadonlyMap<string, Pick<Payment, 'reason' | 'reversedById'>>

type Loaded = { totals: DayTotals; marks: Marks }

type Props = {
  userId?: string
  /** Emails by user id; empty for a user who may not read them. */
  recorders: ReadonlyMap<string, string>
  choice: DayChoice
  onChoose: (choice: DayChoice) => void
}

/**
 * The money recorded for one date, by method, by person and till, and row by row. Every figure is the server's; only the
 * "Total" lines are added here. It is not the cash in the drawer, and the line under the filters says so.
 */
export function DayTotal({ userId, recorders, choice, onChoose }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const t = (key: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(key), values)
  const missing = t('sales.missing')

  const [tills, setTills] = useState<readonly WarehouseName[]>([])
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
  const who = (createdBy: string | null) =>
    !createdBy ? missing : createdBy === userId ? t('journal.recordedByYou') : (recorders.get(createdBy) ?? missing)

  const journal = useJournal<Loaded>(
    JSON.stringify(choice),
    async (_cursor, signal) => {
      const totals = await getDayTotals(choice.date, choice.warehouseId, signal)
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
  const date = choice.date || (loaded?.totals.date ?? '')
  // What is being typed into the date box while it is not yet a date the server answers: a year arrives digit by digit.
  const [typed, setTyped] = useState<string | null>(null)

  const go = (next: string) => {
    setTyped(null)
    onChoose({ ...choice, date: next })
  }

  // In the drawing's words: nothing "failed to load" for a member who may not read it.
  if (journal.cause instanceof ForbiddenError) return <NoPermission text={t('journal.forbidden')} onRetry={journal.reload} />

  const arrow = (days: -1 | 1) => {
    const label = t(days < 0 ? 'dayTotal.previous' : 'dayTotal.next')
    return (
      <button
        type="button"
        className="journal-button"
        aria-label={label}
        title={label}
        disabled={!date || date === (days < 0 ? FIRST : LAST)}
        onClick={() => go(shift(date, days))}
      >
        {days < 0 ? <ChevronLeft /> : <ChevronRight />}
      </button>
    )
  }

  return (
    <div className="journal-panel day-total" aria-busy={journal.loading}>
      <div className="journal-filters day-filters">
        <div className="day-date">
          {arrow(-1)}
          <input
            type="date"
            aria-label={t('journal.column.date')}
            min={FIRST}
            max={LAST}
            value={typed ?? date}
            onChange={(event) => {
              const next = event.target.value
              if (next >= FIRST && next <= LAST) go(next)
              else setTyped(next)
            }}
            onBlur={() => setTyped(null)}
          />
          {arrow(1)}
          <button type="button" className="journal-button" onClick={() => go('')}>
            {t('dayTotal.today')}
          </button>
        </div>
        {tills.length > 1 && (
          <label className="day-till">
            {t('payment.till')}
            <select value={choice.warehouseId} onChange={(event) => onChoose({ ...choice, warehouseId: event.target.value })}>
              <option value="">{t('journal.filter.warehouseAll')}</option>
              {tills.map((till) => (
                <option key={till.id} value={till.id}>
                  {till.name}
                </option>
              ))}
            </select>
          </label>
        )}
      </div>
      <p className="day-note">
        {!choice.warehouseId && <strong>{t('dayTotal.allTills')} </strong>}
        {t('dayTotal.note')}
      </p>
      {journal.error && <LoadError text={journal.error} cause={journal.cause} onRetry={journal.reload} />}
      {journal.loading && <Skeleton />}
      {loaded && <Figures loaded={loaded} who={who} tillName={tillName} allTills={!choice.warehouseId} />}
      {loaded && loaded.totals.rows.length === 0 && <EmptyState title={t('dayTotal.empty')} />}
      {loaded && loaded.totals.rows.length > 0 && (
        <Entries
          key={`rows:${JSON.stringify(choice)}`}
          heading={t('dayTotal.entriesDated', { date: formatDate(loaded.totals.date, format) })}
          rows={loaded.totals.rows}
          currency={loaded.totals.currency}
          marks={loaded.marks}
          who={who}
          tillName={choice.warehouseId ? undefined : tillName}
        />
      )}
      {loaded && loaded.totals.otherDate.length > 0 && (
        <Entries
          key={`other:${JSON.stringify(choice)}`}
          heading={t('dayTotal.otherDateTitle', { date: formatDate(loaded.totals.date, format) })}
          rows={loaded.totals.otherDate}
          currency={loaded.totals.currency}
          marks={loaded.marks}
          who={who}
          tillName={choice.warehouseId ? undefined : tillName}
          dated
        />
      )}
    </div>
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

/** The rows themselves, a page at a time: each row's invoice is read when it first shows. */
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
  const invoices = useInvoiceRefs(shown.map((row) => row.invoiceId))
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
            <th scope="col">{t('journal.column.invoice')}</th>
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
              {plain('journal.column.invoice', invoices[row.invoiceId]?.number ?? missing)}
              {plain('journal.column.customer', invoices[row.invoiceId]?.customer ?? missing)}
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
