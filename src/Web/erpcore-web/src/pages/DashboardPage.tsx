import { useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { Calculating, LoadError } from '../components/states'
import { useWindowState } from '../components/windowContext'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatAmount, formatDate, formatDateTime, formatMoney, formatQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { listPostingFailures } from '../ledger/api'
import { getDashboard, type Dashboard } from '../reporting/api'
import { heavyReadRefusal } from '../reporting/heavyRead'
import { WAY_TITLE } from '../reporting/wayTitle'
import { hasStockStates } from '../series/api'
import { INVOICE_PAGE_SIZE, listInvoices } from '../sales/api'
import { useVatWords } from '../sales/useVatWords'
import { useVatPayerToday } from '../sales/useVatPayerToday'

/** How many months the period box offers. */
const PERIODS = 12

type Text = (id: MessageKey, values?: Record<string, string | number>) => string

/** `yyyy-MM` moved by whole months. */
function addMonths(month: string, by: number): string {
  const [year, number] = month.split('-').map(Number)
  const total = year * 12 + number - 1 + by
  return `${Math.floor(total / 12)}-${String((total % 12) + 1).padStart(2, '0')}`
}

/** The last day of a `yyyy-MM` month. */
function monthEnd(month: string): string {
  const [year, number] = month.split('-').map(Number)
  return `${month}-${new Date(Date.UTC(year, number, 0)).getUTCDate()}`
}

/**
 * What needs attention now. A count the member may not read is null and its line is left out; one that could not be read is
 * undefined: its line is left out too, and nothing is said about there being nothing to do (GH #1005).
 */
interface Attention {
  drafts: string | null | undefined
  failures: number | null | undefined
}

const unread = (cause: unknown) => (cause instanceof ForbiddenError ? null : undefined)

/**
 * Key figures (design "Dashboard"): sales, receivables and stock as of the chosen month, a twelve-month sales chart, today
 * by shop, what needs attention and the largest customers. The figures come in one answer. A part the API refuses is one the
 * member may not read, so it is not drawn at all.
 */
export function DashboardPage({ onOpen }: { onOpen?: (sectionId: string, itemId: string, recordId?: string) => void }) {
  const intl = useIntl()
  const reasonOf = useReason()
  const text: Text = (id, values) => intl.formatMessage(message(id), values)
  const payer = useVatPayerToday()
  const format = useDisplayFormat()
  // The window stays mounted: the figures are read again every time it is shown, the old ones staying until then.
  const { visit } = useWindowState()
  // The chosen past month, or '' for the current one.
  const [month, setMonth] = useState('')
  const [refresh, setRefresh] = useState(0)
  const [today, setToday] = useState<string | null>(null)
  const [loaded, setLoaded] = useState<{ month: string; data: Dashboard; at: string } | null>(null)
  const [error, setError] = useState<{ month: string; cause: unknown } | null>(null)
  // Which request has been answered: until it is the one asked, the page says the figures are on their way.
  const [answered, setAnswered] = useState('')
  const asked = `${visit} ${refresh} ${month}`
  const [attention, setAttention] = useState<Attention>({ drafts: null, failures: null })
  const { user } = useAuth()
  /** With goods states "out of stock" means nothing left that may be sold, and the tile says so in words. */
  const [states, setStates] = useState(false)

  useEffect(() => {
    const controller = new AbortController()
    getDashboard(controller.signal, month ? monthEnd(month) : undefined)
      .then((data) => {
        if (controller.signal.aborted) return
        setAnswered(asked)
        setError(null)
        setLoaded({ month, data, at: new Date().toISOString() })
        if (!month) setToday(data.today)
      })
      .catch((cause: unknown) => {
        if (controller.signal.aborted) return
        setAnswered(asked)
        setError({ month, cause })
      })
    return () => controller.abort()
  }, [asked, month])

  useEffect(() => {
    const controller = new AbortController()
    const { signal } = controller
    void Promise.all([
      listInvoices(null, signal, { kind: 'invoice', status: 'draft' }).then(
        (drafts) => (drafts.length >= INVOICE_PAGE_SIZE ? `${drafts.length}+` : String(drafts.length)),
        unread,
      ),
      listPostingFailures(true, signal).then((failures) => failures.length, unread),
    ]).then(([drafts, failures]) => {
      if (!signal.aborted) setAttention({ drafts, failures })
    })
    return () => controller.abort()
  }, [visit, refresh])

  const readsStates = can(user, 'inventory.read') && loaded?.data.stock?.value != null

  useEffect(() => {
    if (!readsStates) return
    const controller = new AbortController()
    hasStockStates(controller.signal).then(
      (next) => {
        if (!controller.signal.aborted) setStates(next)
      },
      // Unknown: the tile stays as it is without states.
      () => {},
    )
    return () => controller.abort()
  }, [readsStates, visit, refresh])

  // The figures' turn did not come, or they are too many (ERPCO-738): only their place says so, the rest of the page works.
  const refused = error && error.month === month ? heavyReadRefusal(error.cause) : null
  if (error && heavyReadRefusal(error.cause) === null) {
    return <p role="alert" className="error">{reasonOf(error.cause)}</p>
  }

  const link = (sectionId: string, itemId: string, label: string) =>
    onOpen && (
      <button type="button" className="dashboard-link" onClick={() => onOpen(sectionId, itemId)}>
        {label}
      </button>
    )
  // There is no filter on this page, so "too much data" points to the reports.
  const notice = refused && (
    <LoadError
      text={text(refused === 'refusal.app.report_too_large' ? 'dashboard.tooLarge' : refused)}
      cause={error?.cause}
      onRetry={() => {
        setError(null)
        setRefresh((value) => value + 1)
      }}
    />
  )
  const attentionCard = (attention.drafts != null || attention.failures != null) && (
    <section className="dashboard-card">
      <h3>{text('dashboard.attention')}</h3>
      <ul className="dashboard-attention">
        {attention.drafts != null && attention.drafts !== '0' && (
          <li>
            <strong>{attention.drafts}</strong>
            {link('sales', 'sales.documents', text('dashboard.attention.drafts'))}
          </li>
        )}
        {attention.failures != null && attention.failures > 0 && (
          <li>
            <strong>{attention.failures}</strong>
            {link('reports', 'reports.postingFailures', text('dashboard.attention.failures'))}
          </li>
        )}
      </ul>
      {/* A count the member may not read is not theirs to act on: an empty box says so either way (GH #1005). */}
      {(attention.drafts === null || attention.drafts === '0') && (attention.failures === null || attention.failures === 0) && (
        <p className="muted">{text('dashboard.attention.none')}</p>
      )}
    </section>
  )

  const waiting = answered !== asked
  const monthName = (value: string) => text(`dashboard.month.${value.slice(5)}` as MessageKey)
  // With figures read before, the period and Refresh stay: a refused month must not trap the reader.
  const head = loaded && (
    <div className="dashboard-head">
      <h2>{text('dashboard.title')}</h2>
      <label>
        {text('dashboard.period')}
        <select value={month} onChange={(event) => setMonth(event.target.value)}>
          {Array.from({ length: PERIODS }, (_, back) => {
            const value = addMonths((today ?? loaded.data.today).slice(0, 7), -back)
            return (
              <option key={value} value={back === 0 ? '' : value}>
                {`${monthName(value)} ${value.slice(0, 4)}`}
              </option>
            )
          })}
        </select>
      </label>
      <button type="button" className="journal-button" onClick={() => setRefresh((value) => value + 1)}>
        {text('dashboard.refresh')}
      </button>
      {/* The date and time are of the figures on screen: with another month's refused there are none. */}
      {!(refused && loaded.month !== month) && (
        <span className="muted">
          {text('dashboard.asOf', { date: formatDate(loaded.data.today, format), currency: loaded.data.currency })}
          {' · '}
          {text('dashboard.updated', { time: formatDateTime(loaded.at, format) })}
        </span>
      )}
    </div>
  )

  // Figures of another month never stand under a refusal for the chosen one.
  if (!loaded || (refused && loaded.month !== month)) {
    return (
      <section className="dashboard">
        {head || (
          <div className="dashboard-head">
            <h2>{text('dashboard.title')}</h2>
          </div>
        )}
        {waiting && <Calculating />}
        {notice ? (
          <>
            {notice}
            <div className="dashboard-side">{attentionCard}</div>
          </>
        ) : (
          <>
            <div className="dashboard-waiting">
              <div className="tiles" aria-hidden="true">
                {[0, 1, 2, 3].map((tile) => (
                  <article key={tile} className="tile">
                    <span />
                    <span />
                    <span />
                  </article>
                ))}
              </div>
            </div>
            <div className="dashboard-columns">
              <div className="dashboard-card dashboard-trend dashboard-waiting-trend" aria-hidden="true" />
              <div className="dashboard-side">{attentionCard}</div>
            </div>
          </>
        )}
      </section>
    )
  }

  const { data } = loaded
  const current = data.today.slice(0, 7)
  const money = (value: string | null) => formatMoney(value ?? '0', data.currency, format)

  return (
    <section className="dashboard">
      {head}

      {waiting && <Calculating />}
      {notice}

      <div className="tiles">
        {data.sales && (
          <>
            <article className="tile">
              <h3>{text('dashboard.salesOf', { month: monthName(current) })}</h3>
              <p className="kpi">{money(data.sales.thisMonth)}</p>
              {payer !== false && <p className="muted">{text('dashboard.withoutVat')}</p>}
            </article>
            <article className="tile">
              <h3>{text('dashboard.salesOf', { month: monthName(addMonths(current, -1)) })}</h3>
              <p className="kpi">{money(data.sales.lastMonth)}</p>
              {payer !== false && <p className="muted">{text('dashboard.withoutVat')}</p>}
            </article>
          </>
        )}
        {data.receivables && (
          <article className="tile">
            <h3>{text('dashboard.openReceivables')}</h3>
            <p className="kpi">{money(data.receivables.open)}</p>
            <p className="muted">{text('dashboard.overdue', { amount: money(data.receivables.overdue) })}</p>
            {link('reports', 'reports.receivables', text('nav.item.receivables'))}
          </article>
        )}
        {data.stock?.value != null && (
          <article className="tile">
            <h3>{text('dashboard.stockValue')}</h3>
            <p className="kpi">{money(data.stock.value)}</p>
            <p className="muted" title={states ? undefined : text('dashboard.outOfStock.note')}>
              {text('dashboard.outOfStock', { count: data.stock.outOfStockProducts ?? 0 })}
            </p>
            {states && <p className="muted">{text('dashboard.outOfStock.note.states')}</p>}
            {data.stock.onTheWay && data.stock.onTheWay.length > 0 && (
              <>
                <p className="muted">{text('dashboard.stockValue.included')}</p>
                <ul className="dashboard-on-the-way">
                  {data.stock.onTheWay.map((row) => (
                    <li key={`${row.warehouseId}.${row.onTheWay}`}>
                      <span>{text(WAY_TITLE[row.onTheWay ?? 'to'], { name: row.warehouseName ?? '' })}</span>
                      <strong>{formatAmount(row.value ?? '0', format)}</strong>
                    </li>
                  ))}
                </ul>
              </>
            )}
            {link('reports', 'reports.stock', text('nav.item.stockBalances'))}
          </article>
        )}
      </div>

      <div className="dashboard-columns">
        {data.sales?.trend && data.sales.trend.length > 0 && (
          <Trend points={data.sales.trend} current={current} currency={data.currency} />
        )}

        <div className="dashboard-side">
          {data.day && <ShopsDay day={data.day} currency={data.currency} onOpenShop={onOpen && ((id) => onOpen('sales', 'sales.receipts', id))} />}
          {attentionCard}
          {data.sales?.top && data.sales.top.rows.length > 0 && (
            <TopCustomers top={data.sales.top} currency={data.currency} month={monthName(current)} />
          )}
        </div>
      </div>
    </section>
  )
}

/**
 * What each shop sold and took today, and what is counted. A column the member may not read is not drawn. A shop's name opens
 * its day total, for a member who may read the money.
 */
function ShopsDay({
  day,
  currency,
  onOpenShop,
}: {
  day: NonNullable<Dashboard['day']>
  currency: string
  onOpenShop?: (warehouseId: string) => void
}) {
  const intl = useIntl()
  const words = useVatWords()
  const text: Text = (id, values) => intl.formatMessage(message(words(id)), values)
  const format = useDisplayFormat()
  const amounts = ({ sales, money }: { sales: string | null; money: string | null }) => (
    <>
      {day.sales != null && <td className="amount">{formatAmount(sales ?? '0', format)}</td>}
      {day.money != null && <td className="amount">{formatAmount(money ?? '0', format)}</td>}
    </>
  )

  const shopName = ({ warehouseId, name }: { warehouseId: string | null; name: string | null }) => {
    const shown = name ?? text('dashboard.day.noShop')
    return warehouseId && onOpenShop && day.money != null ? (
      <button type="button" className="dashboard-link" onClick={() => onOpenShop(warehouseId)}>
        {shown}
      </button>
    ) : (
      shown
    )
  }

  // Without the right to sales the page cannot say that nothing was sold.
  if (day.sales != null && day.shops.length === 0) {
    return (
      <section className="dashboard-card">
        <h3>{text('dashboard.day', { currency })}</h3>
        <p className="muted">{text('dashboard.day.none')}</p>
      </section>
    )
  }

  return (
    <section className="dashboard-card">
      <h3>{text('dashboard.day', { currency })}</h3>
      <table className="dashboard-table">
        <thead>
          <tr>
            <th scope="col">{text('dashboard.day.shop')}</th>
            {day.sales != null && <th scope="col" className="amount">{text('dashboard.day.sales')}</th>}
            {day.money != null && <th scope="col" className="amount">{text('dashboard.day.money')}</th>}
          </tr>
        </thead>
        <tbody>
          {day.shops.map((shop) => (
            <tr key={shop.warehouseId ?? ''}>
              <th scope="row">{shopName(shop)}</th>
              {amounts(shop)}
            </tr>
          ))}
        </tbody>
        <tfoot>
          <tr>
            <th scope="row">{text('dashboard.day.total')}</th>
            {amounts(day)}
          </tr>
        </tfoot>
      </table>
      <p className="muted">
        {[day.sales != null && text('dashboard.day.note.sales'), day.money != null && text('dashboard.day.note.money')]
          .filter(Boolean)
          .join(' ')}
      </p>
    </section>
  )
}

/** The largest customers of the month and what the others bought together. */
function TopCustomers({ top, currency, month }: { top: NonNullable<NonNullable<Dashboard['sales']>['top']>; currency: string; month: string }) {
  const intl = useIntl()
  const text: Text = (id, values) => intl.formatMessage(message(id), values)
  const format = useDisplayFormat()
  const total = Number(top.total)
  const share = (net: string) =>
    total > 0 ? formatQuantity(String(Math.round((Number(net) / total) * 1000) / 10), format) : '—'

  return (
    <section className="dashboard-card">
      <h3>{text('dashboard.top', { month })}</h3>
      <table className="dashboard-table">
        <thead>
          <tr>
            <th scope="col">{text('dashboard.top.customer')}</th>
            <th scope="col" className="amount">{text('dashboard.sales', { currency })}</th>
            <th scope="col" className="amount">{text('dashboard.top.share')}</th>
          </tr>
        </thead>
        <tbody>
          {top.rows.map((row) => (
            <tr key={row.customerId}>
              <th scope="row">{row.name}</th>
              <td className="amount">{formatAmount(row.net, format)}</td>
              <td className="amount">{share(row.net)}</td>
            </tr>
          ))}
        </tbody>
        {top.others > 0 && (
          <tfoot>
            <tr>
              <th scope="row">{text('dashboard.top.rest', { count: top.others })}</th>
              <td className="amount">{formatAmount(top.othersNet, format)}</td>
              <td className="amount">{share(top.othersNet)}</td>
            </tr>
          </tfoot>
        )}
      </table>
    </section>
  )
}

/** A round step that puts about four grid lines under the largest bar. */
function gridStep(largest: number): number {
  const raw = largest / 4 || 1
  const scale = 10 ** Math.floor(Math.log10(raw))
  return ([1, 2, 5].find((factor) => factor * scale >= raw) ?? 10) * scale
}

/** Twelve monthly bars, drawn as plain SVG: the app has no chart dependency and does not need one for this. */
function Trend({ points, current, currency }: { points: { month: string; amount: string }[]; current: string; currency: string }) {
  const intl = useIntl()
  const words = useVatWords()
  const text: Text = (id, values) => intl.formatMessage(message(words(id)), values)
  const format = useDisplayFormat()
  const [asTable, setAsTable] = useState(false)
  const scroller = useRef<HTMLDivElement>(null)

  // A phone shows only part of the chart, so it opens on the newest months rather than a year back.
  useEffect(() => {
    if (scroller.current) scroller.current.scrollLeft = scroller.current.scrollWidth
  }, [asTable, current])

  const values = points.map((point) => Number(point.amount))
  const largest = Math.max(...values, 0)
  const smallest = Math.min(...values, 0)
  // Large figures are drawn in thousands, so twelve of them fit side by side.
  const thousands = Math.max(largest, -smallest) >= 10000
  const unit = thousands ? 1000 : 1
  const label = (value: number) => formatQuantity(String(thousands ? Math.round(value / 100) / 10 : Math.round(value)), format)
  const step = gridStep(Math.max(largest, -smallest) / unit) * unit
  const high = Math.ceil(largest / step) * step || step
  const low = Math.floor(smallest / step) * step
  const ticks = Array.from({ length: Math.round((high - low) / step) + 1 }, (_, index) => low + index * step)

  const width = 640
  const height = 200
  const left = 44
  const top = 18
  const gap = 10
  const bar = (width - left - gap * points.length) / points.length
  const y = (value: number) => top + ((high - value) / (high - low)) * height
  const monthName = (month: string) => text(`dashboard.monthShort.${month.slice(5)}` as MessageKey)

  return (
    <section className="dashboard-card dashboard-trend">
      <div className="dashboard-card-head">
        <h3>{text('dashboard.trend')}</h3>
        <span className="muted">
          {text(thousands ? 'dashboard.trend.thousands' : 'dashboard.trend.note', { currency })}
        </span>
      </div>
      {asTable ? (
        <table className="dashboard-table">
          <thead>
            <tr>
              <th scope="col">{text('dashboard.trend.month')}</th>
              <th scope="col" className="amount">{text('dashboard.sales', { currency })}</th>
            </tr>
          </thead>
          <tbody>
            {points.map((point) => (
              <tr key={point.month}>
                <th scope="row">{`${monthName(point.month)} ${point.month.slice(0, 4)}`}</th>
                <td className="amount">{formatAmount(point.amount, format)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      ) : (
        <div className="dashboard-chart" ref={scroller}>
          <svg viewBox={`0 0 ${width} ${top + height + 24}`} role="img" aria-label={text('dashboard.trend.label', { currency })} className="trend">
            {ticks.map((tick) => (
              <g key={tick}>
                <line x1={left} x2={width} y1={y(tick)} y2={y(tick)} className={tick === 0 ? 'baseline' : 'grid'} />
                <text x={left - 8} y={y(tick) + 4} textAnchor="end" className="axis">
                  {label(tick)}
                </text>
              </g>
            ))}
            {points.map((point, index) => {
              const value = Number(point.amount)
              const x = left + gap / 2 + index * (bar + gap)
              return (
                <g key={point.month}>
                  <rect
                    x={x}
                    y={Math.min(y(value), y(0))}
                    width={bar}
                    height={Math.max(Math.abs(y(0) - y(value)), value === 0 ? 0 : 1)}
                    className={value < 0 ? 'bar negative' : point.month === current ? 'bar current' : 'bar'}
                  >
                    <title>{`${point.month}: ${formatMoney(point.amount, currency, format)}`}</title>
                  </rect>
                  {value !== 0 && (
                    <text x={x + bar / 2} y={value < 0 ? y(value) + 12 : y(value) - 5} textAnchor="middle" className="value">
                      {label(value)}
                    </text>
                  )}
                  <text x={x + bar / 2} y={top + height + 18} textAnchor="middle" className="axis">
                    {monthName(point.month)}
                  </text>
                </g>
              )
            })}
          </svg>
        </div>
      )}
      {!asTable && (
        // The same twelve months as rows, for a phone, where the drawn chart would be too small to read. Hidden elsewhere.
        <ol className="trend-rows">
          {points.map((point) => {
            const value = Number(point.amount)
            const share = Math.min(100, (Math.abs(value) / (Math.max(largest, -smallest) || 1)) * 100)
            return (
              <li key={point.month} className={point.month === current ? 'current' : undefined}>
                <span className="trend-month">{`${monthName(point.month)} ${point.month.slice(2, 4)}`}</span>
                <span className="trend-track" aria-hidden="true">
                  <span className={value < 0 ? 'trend-fill negative' : 'trend-fill'} style={{ inlineSize: `${share}%` }} />
                </span>
                <span className="trend-figure">{label(value)}</span>
              </li>
            )
          })}
        </ol>
      )}
      <button type="button" className="dashboard-link" onClick={() => setAsTable((value) => !value)}>
        {text(asTable ? 'dashboard.trend.showChart' : 'dashboard.trend.showTable')}
      </button>
    </section>
  )
}
