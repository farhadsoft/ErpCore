import { useRef, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { Calculating, Skeleton } from '../components/states'
import { PagePrintHead } from '../documents/PagePrintHead'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatAmount, formatDate, formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { listLink } from '../journal/listLink'
import { periodRange, THIS_MONTH, type PeriodChoice } from '../journal/period'
import { getCalendar } from '../settings/api'
import { listPostingFailures, listUnposted } from './api'
import {
  countOpenStockCounts,
  countSalesDrafts,
  countStockDrafts,
  getMonthEndMoney,
  getMonthEndReports,
  listPostingRoles,
  type MonthEndCheck,
  type MonthEndCount,
} from './monthEndApi'
import { ReadFailure } from './ReadFailure'
import { useRead } from './useRead'

/** `yyyy-MM` moved by whole months. */
function shiftMonth(month: string, by: number): string {
  const total = Number(month.slice(0, 4)) * 12 + Number(month.slice(5, 7)) - 1 + by
  return `${Math.floor(total / 12)}-${String((total % 12) + 1).padStart(2, '0')}`
}

/** In a month's first 15 days the one before it is the one being closed: the page opens on that until it is closed (decision 224). */
function openingMonth(today: string, closedUntil: string | null): string {
  const current = today.slice(0, 7)
  if (!today || Number(today.slice(8, 10)) > 15) return current
  const before = shiftMonth(current, -1)
  const { to } = periodRange(THIS_MONTH, `${before}-01`)
  return closedUntil !== null && to !== null && closedUntil >= to ? current : before
}

type CheckLine = {
  number: number
  name: MessageKey
  /** The posting role whose account is the journal's side. */
  role: string
  /** The role is a family, as the server adds it up: `revenue_goods` and `revenue_services`, and per-rate overrides. */
  family?: boolean
  /** A balance at the end of the month is compared, or the month's turnover. */
  side: 'closing' | 'turnover'
}

const CHECKS: readonly CheckLine[] = [
  { number: 1, name: 'monthEnd.check.stockValue', role: 'inventory', side: 'closing' },
  { number: 2, name: 'monthEnd.check.receivables', role: 'receivables', side: 'closing' },
  { number: 3, name: 'monthEnd.check.salesNet', role: 'revenue', family: true, side: 'turnover' },
  { number: 4, name: 'monthEnd.check.salesVat', role: 'vat_output', family: true, side: 'turnover' },
  { number: 5, name: 'monthEnd.check.cash', role: 'cash', side: 'turnover' },
  { number: 6, name: 'monthEnd.check.bank', role: 'bank', side: 'turnover' },
  { number: 7, name: 'monthEnd.check.orderMoney', role: 'customer_advances', side: 'closing' },
]

/** Counts with a difference shown before "Show all". */
const COUNTS_SHOWN = 5

/**
 * "Ay sonu" (decision 210): the month is chosen once, and the seven checks of the accountant's guide stand side by side, each side
 * a link to where its figure can be looked into. A figure that was not read is a dash, never a match.
 */
export function MonthEnd({
  onOpen,
  initialMonth,
}: {
  onOpen: (sectionId: string, itemId: string, recordId?: string) => void
  /** The `yyyy-MM` a link asks for; this month without one. */
  initialMonth?: string
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { user } = useAuth()
  const label = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)

  const calendar = useRead('calendar', getCalendar)
  const today = calendar.data?.today ?? ''
  const [chosen, setChosen] = useState(initialMonth ?? '')
  const month = chosen || openingMonth(today, calendar.data?.closedUntil ?? null)
  // The month whose counts with a difference are all on screen.
  const [allCountsOf, setAllCountsOf] = useState('')
  const beforeClosing = useRef<HTMLHeadingElement>(null)
  const { from, to } = periodRange(THIS_MONTH, month && `${month}-01`)
  const first = from ?? ''
  const last = to ?? ''

  // The money checks hold the journal's figures, so the server asks for the ledger right as well.
  const readsMoney = can(user, 'payments.read') && can(user, 'payments.out') && can(user, 'ledger.read')
  const readsSales = can(user, 'sales.read')
  const readsStock = can(user, 'inventory.read')

  const reports = useRead(month || null, (signal) => getMonthEndReports(month, signal))
  const money = useRead((readsMoney && month) || null, (signal) => getMonthEndMoney(month, signal))
  const roles = useRead('roles', listPostingRoles)
  const salesDrafts = useRead((readsSales && last) || null, (signal) => countSalesDrafts(last, signal))
  const stockDrafts = useRead((readsStock && last) || null, (signal) => countStockDrafts(last, signal))
  const unposted = useRead('unposted', listUnposted)
  const failures = useRead('failures', (signal) => listPostingFailures(true, signal))
  const openCounts = useRead((readsStock && last) || null, (signal) => countOpenStockCounts(last, signal))
  // Drafts dated in the closed days, up to the end of the month shown: the month after a closed one still holds them. When the
  // whole month shown is closed, its own counts above are these.
  const closedUntil = calendar.data?.closedUntil ?? null
  const closedTo = closedUntil && last ? (closedUntil < last ? closedUntil : last) : ''
  const apart = closedTo !== '' && closedTo !== last
  const earlierSales = useRead((readsSales && apart && closedTo) || null, (signal) => countSalesDrafts(closedTo, signal))
  const earlierStock = useRead((readsStock && apart && closedTo) || null, (signal) => countStockDrafts(closedTo, signal))
  const earlierCounts = useRead((readsStock && apart && closedTo) || null, (signal) => countOpenStockCounts(closedTo, signal))
  const reads = [calendar, reports, money, roles, salesDrafts, stockDrafts, unposted, failures, openCounts, earlierSales, earlierStock, earlierCounts]

  const busy = calendar.loading || reports.loading || money.loading || roles.loading
  const figures = new Map<number, MonthEndCheck>(
    [...(reports.data?.checks ?? []), ...(money.data?.checks ?? [])].map((check) => [check.number, check]),
  )
  const results = CHECKS.map((line) => figures.get(line.number)?.matches ?? null)
  const matched = results.filter((result) => result === true).length
  const differences = results.filter((result) => result === false).length
  const unread = CHECKS.length - matched - differences
  // A dash with no failure above it is a right the member does not have.
  const withheld = (unread > 0 && !reports.failure && !money.failure) || !readsSales || !readsStock

  /** The accounts whose entries the server adds up for the line, each once. */
  const accountsOf = ({ role, family }: CheckLine) => {
    const mapped = (roles.data ?? []).filter(
      (one) => one.role === role || (family && (one.role.startsWith(`${role}_`) || one.role.startsWith(`${role}.`))),
    )
    return [...new Set(mapped.map((one) => one.accountCode))].sort()
  }

  const below = money.data?.tillsBelowZero ?? []
  const counts = money.data?.counts
  const differing = counts?.differing ?? []
  const toLookAt = below.length + differing.length
  // A month that is not over yet is looked at as of today.
  const asOf = last > today ? today : last

  /** What one count found: money not recorded where the program had the till below zero (decision 222), else short or over. */
  const found = (row: MonthEndCount) => {
    const short = row.difference.startsWith('-')
    const name = row.expected.startsWith('-') ? 'tillCount.unrecorded' : short ? 'tillCount.short' : 'tillCount.over'
    return `${label(name)} ${formatMoney(row.difference.replace(/^-/, ''), money.data!.currency, format)}`
  }

  const currency = reports.data?.currency
  const amount = (value: string | null | undefined) => (value == null ? '—' : formatAmount(value, format))

  const monthName = month && `${label(`dashboard.month.${month.slice(5)}` as MessageKey)} ${month.slice(0, 4)}`

  /** A link to another screen for a member who has it, and plain words for one who does not. */
  const link = (allowed: boolean, text: ReactNode, sectionId: string, itemId: string, recordId?: string) =>
    allowed ? (
      <button type="button" className="link-button" onClick={() => onOpen(sectionId, itemId, recordId)}>
        {text}
      </button>
    ) : (
      text
    )

  /** The lists whose rows make up the money of the month: there is no one list of all of it. */
  const moneyParts = () => {
    const period = listLink({ from: first, to: last })
    const pays = can(user, 'payments.out')
    const current = today.slice(0, 7)
    // The moves between tills are listed for this month and the one before it only. This month's link says so too: an open
    // tills window would otherwise stay on what it showed last.
    const moves = month === current ? listLink({}) : month === shiftMonth(current, -1) ? listLink({ lastMonth: true }) : null
    return (
      <span className="month-end-parts">
        {link(can(user, 'payments.read'), label('nav.item.paymentReceipts'), 'sales', 'sales.receipts', period)}
        {link(pays, label('nav.item.expenses'), 'cash', 'cash.expenses', period)}
        {link(pays, label('nav.item.supplierPayments'), 'cash', 'cash.supplierPayments', period)}
        {moves !== null && link(pays, label('monthEnd.moves'), 'cash', 'cash.tills', moves)}
        {link(pays, label('nav.item.openingMoney'), 'cash', 'cash.openingMoney')}
      </span>
    )
  }

  const documentsSide = (line: CheckLine) => {
    const name = label(line.name, { date: last ? formatDate(last, format) : '' })
    switch (line.number) {
      case 1:
        return link(can(user, 'reporting.stock'), name, 'reports', 'reports.stock', listLink({ asOf: last }))
      case 2:
        return link(can(user, 'reporting.receivables'), name, 'reports', 'reports.receivables', listLink({ asOf: last }))
      case 3:
      case 4:
        return link(can(user, 'reporting.sales'), name, 'reports', 'reports.analysis', listLink({ from: first, to: last }))
      case 7:
        return link(can(user, 'payments.read'), name, 'sales', 'sales.receipts', listLink({ held: last }))
      default:
        return (
          <>
            {name}
            {moneyParts()}
          </>
        )
    }
  }

  const journalSide = (line: CheckLine) => {
    const codes = accountsOf(line)
    if (codes.length === 0) return '—'
    // The month alone for a balance too: the card carries what came before it as its opening balance (ERPCO-1051).
    const period: PeriodChoice = { kind: 'range', from: first, to: last }
    return (
      <span className="month-end-accounts">
        {codes.map((code) => (
          <span key={code}>
            {link(
              can(user, 'ledger.read'),
              label(`monthEnd.account.${line.side}`, { code }),
              'reports',
              'reports.accountCard',
              JSON.stringify({ code, period }),
            )}
          </span>
        ))}
      </span>
    )
  }

  const state: MessageKey = !closedUntil
    ? 'monthEnd.period.open'
    : closedUntil >= last
      ? 'monthEnd.period.closed'
      : closedUntil >= first
        ? 'monthEnd.period.part'
        : 'monthEnd.period.openAfter'

  const missing = unposted.data && failures.data ? unposted.data.total + failures.data.length : null
  const lookBefore = () => {
    beforeClosing.current?.scrollIntoView?.({ block: 'start' })
    beforeClosing.current?.focus({ preventScroll: true })
  }

  // What to do with each kind of draft that is there in the closed days.
  const closedSales = apart ? earlierSales : salesDrafts
  const closedStock = apart ? earlierStock : stockDrafts
  const closedCounts = apart ? earlierCounts : openCounts
  const warehouseDrafts = (closedStock.data?.count ?? 0) + (closedCounts.data?.count ?? 0)
  const remedies: MessageKey[] = [
    ...(closedSales.data?.invoices ? (['monthEnd.closedDrafts.invoice'] as const) : []),
    ...(closedSales.data?.returns ? (['monthEnd.closedDrafts.creditNote'] as const) : []),
    ...(warehouseDrafts > 0 ? (['monthEnd.closedDrafts.stock'] as const) : []),
  ]
  const closedDrafts: MessageKey[] = closedTo && remedies.length > 0 ? [...remedies, 'monthEnd.closedDrafts.reopen'] : []

  const count = (read: { data: { count: number } | null }) => read.data?.count ?? '—'
  /** A list's link says how many of the line's drafts are in it, once they are read. */
  const listName = (name: MessageKey, n: number | undefined) => (n === undefined ? label(name) : `${label(name)} (${n})`)

  return (
    <section className="records journal month-end" aria-busy={busy}>
      <PagePrintHead period={monthName} />
      <div className="journal-heading">
        <h2>{label('nav.item.monthEnd')}</h2>
        {currency && <span className="muted">{label('trialBalance.currency', { currency })}</span>}
      </div>

      <div className="journal-filters month-end-controls">
        <span className="month-end-month">
          <button
            type="button"
            className="journal-button"
            aria-label={label('monthEnd.previous')}
            disabled={!month}
            onClick={() => setChosen(shiftMonth(month, -1))}
          >
            ‹
          </button>
          <strong aria-live="polite">{monthName}</strong>
          <button
            type="button"
            className="journal-button"
            aria-label={label('monthEnd.next')}
            // A month that has not begun has nothing to check.
            disabled={!month || month >= today.slice(0, 7)}
            onClick={() => setChosen(shiftMonth(month, 1))}
          >
            ›
          </button>
        </span>
        <button type="button" className="journal-button" onClick={() => reads.forEach((read) => read.retry())}>
          {label('monthEnd.again')}
        </button>
        <button type="button" className="journal-button" onClick={() => window.print()}>
          {label('reports.print')}
        </button>
      </div>

      <ReadFailure failure={calendar.failure} failedKey="monthEnd.failed" onRetry={calendar.retry} />
      {month && calendar.data && (
        <p className="month-end-state">
          <strong>{label(state)}</strong>{' '}
          {closedUntil
            ? label(state === 'monthEnd.period.openAfter' ? 'monthEnd.period.earlier' : 'monthEnd.period.until', {
                date: formatDate(closedUntil, format),
              })
            : label('monthEnd.period.never')}
          {state !== 'monthEnd.period.closed' && (
            <>
              {' '}
              {label('monthEnd.period.who')}
              {can(user, 'identity.company.manage') && (
                <>
                  {' '}
                  {link(true, label('nav.item.company'), 'settings', 'settings.company')}
                </>
              )}
            </>
          )}
        </p>
      )}

      <ReadFailure failure={reports.failure} failedKey="monthEnd.failed" onRetry={reports.retry} />
      <ReadFailure failure={money.failure} failedKey="monthEnd.failed" onRetry={money.retry} />
      <ReadFailure failure={roles.failure} failedKey="monthEnd.failed" onRetry={roles.retry} />
      {busy && <Calculating />}
      {busy && <Skeleton silent />}

      {!busy && month && (
        <>
          <h3 className="month-end-title">
            {label('monthEnd.checks')}{' '}
            {differences > 0 ? (
              <span className="month-end-bad">· {label('monthEnd.differences', { n: differences })}</span>
            ) : unread === 0 ? (
              <span className="month-end-ok">· {label('monthEnd.allMatch', { n: matched })}</span>
            ) : null}
            {unread > 0 && <span className="muted"> · {label('monthEnd.someMatch', { n: matched, unread })}</span>}
            {toLookAt > 0 && (
              <>
                {' '}
                <span className="month-end-look">
                  ·{' '}
                  <button type="button" className="link-button" onClick={lookBefore}>
                    {label('monthEnd.lookBefore', { n: toLookAt })}
                  </button>
                </span>
              </>
            )}
          </h3>
          <table role="table" className="journal-table month-end-checks">
            <thead role="rowgroup">
              <tr role="row">
                <th role="columnheader">№</th>
                <th role="columnheader">{label('monthEnd.byDocuments')}</th>
                <th role="columnheader" className="amount">{label('monthEnd.amount')}</th>
                <th role="columnheader">{label('monthEnd.byJournal')}</th>
                <th role="columnheader" className="amount">{label('monthEnd.amount')}</th>
                <th role="columnheader">{label('monthEnd.result')}</th>
              </tr>
            </thead>
            <tbody role="rowgroup">
              {CHECKS.map((line) => {
                const check = figures.get(line.number)
                return (
                  <tr role="row" key={line.number} className={check?.matches === false ? 'month-end-differs' : undefined}>
                    <td role="cell" className="month-end-number">{line.number}</td>
                    <td role="cell" className="month-end-documents">{documentsSide(line)}</td>
                    <td role="cell" className="amount" data-label={label('monthEnd.byDocuments')}>
                      {amount(check?.documents)}
                    </td>
                    <td role="cell" className="month-end-journal">{journalSide(line)}</td>
                    <td role="cell" className="amount" data-label={label('monthEnd.byJournal')}>
                      {amount(check?.journal)}
                    </td>
                    <td role="cell" className="month-end-result">
                      {check?.matches === true ? (
                        <span className="month-end-ok">✓ {label('monthEnd.matches')}</span>
                      ) : check?.matches === false ? (
                        <span className="month-end-bad">
                          ✕ {label('monthEnd.difference', { amount: amount(check.difference) })}
                        </span>
                      ) : (
                        '—'
                      )}
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
          {differences > 0 && <p className="month-end-note">{label('monthEnd.differs')}</p>}
        </>
      )}

      <h3 className="month-end-title" ref={beforeClosing} tabIndex={-1}>
        {label('monthEnd.beforeClosing')}
      </h3>
      {(
        [
          [openCounts, earlierCounts],
          [salesDrafts, earlierSales],
          [stockDrafts, earlierStock],
        ] as const
      ).map(([shown, earlier], index) => (
        <ReadFailure
          key={index}
          failure={shown.failure ?? earlier.failure}
          failedKey="monthEnd.failed"
          onRetry={() => {
            shown.retry()
            earlier.retry()
          }}
        />
      ))}
      <ReadFailure failure={unposted.failure ?? failures.failure} failedKey="monthEnd.failed" onRetry={() => {
        unposted.retry()
        failures.retry()
      }} />
      {/* A closed month's drafts look like any other in the lines below: said first what each can no longer do (ERPCO-1072). */}
      {closedDrafts.length > 0 && (
        <p className="state-banner month-end-closed">
          {[label('monthEnd.closedDrafts', { date: formatDate(closedUntil!, format) }), ...closedDrafts.map((key) => label(key))].join(' ')}
        </p>
      )}
      <ul className="month-end-todo">
        <li>
          {label('monthEnd.salesDrafts', { n: count(salesDrafts) })}
          {readsSales && (
            <span className="month-end-parts">
              {link(true, listName('nav.item.salesDocuments', salesDrafts.data?.invoices), 'sales', 'sales.documents', listLink({ to: last, drafts: true }))}
              {link(true, listName('nav.item.returns', salesDrafts.data?.returns), 'sales', 'sales.returns', listLink({ to: last, drafts: true }))}
            </span>
          )}
        </li>
        <li>
          {label('monthEnd.stockDrafts', { n: count(stockDrafts) })}
          {readsStock && (
            <span className="month-end-parts">
              {link(true, listName('nav.item.goodsReceipt', stockDrafts.data?.receipts), 'warehouse', 'warehouse.receipt', listLink({ to: last, drafts: true }))}
              {link(true, listName('nav.item.transfer', stockDrafts.data?.transfers), 'warehouse', 'warehouse.transfer', listLink({ to: last, drafts: true }))}
            </span>
          )}
        </li>
        <li>
          {label('monthEnd.openCounts', { n: count(openCounts) })}
          {readsStock && (
            <span className="month-end-parts">
              {link(true, label('nav.item.stocktaking'), 'warehouse', 'warehouse.stocktaking', listLink({ to: last, drafts: true }))}
            </span>
          )}
        </li>
        {missing !== null && (
          <li>
            {missing === 0 ? (
              <span className="month-end-ok">✓ {label('monthEnd.nothingMissing')}</span>
            ) : (
              <span className="month-end-bad">
                {link(true, label('monthEnd.missing', { n: missing }), 'reports', 'reports.postingFailures')}
              </span>
            )}
          </li>
        )}
        {counts &&
          (below.length === 0 ? (
            <li>
              <span className="month-end-ok">✓ {label('monthEnd.tills.none')}</span>
            </li>
          ) : (
            <li className="month-end-wide">
              <span className="month-end-bad">
                ✕ {label('monthEnd.tills.below', { date: formatDate(asOf, format), n: below.length })}
              </span>{' '}
              {/* With a marker, as the money lists: an open tills window would otherwise stay on what it showed last. */}
              {link(true, label('monthEnd.tills.open'), 'cash', 'cash.tills', listLink({}))}
              <ul className="month-end-rows">
                {below.map((till) => (
                  <li key={till.warehouseId ?? ''}>
                    <span>{till.warehouseName ?? label('till.noShop')}</span>
                    <span className="month-end-bad">{formatMoney(till.balance, money.data!.currency, format)}</span>
                  </li>
                ))}
              </ul>
            </li>
          ))}
        {counts &&
          (counts.total === 0 ? (
            <li>{label('monthEnd.counts.none')}</li>
          ) : differing.length === 0 ? (
            <li>
              <span className="month-end-ok">✓ {label('monthEnd.counts.matched', { n: counts.total })}</span>
            </li>
          ) : (
            <li className="month-end-wide">
              <span className="month-end-bad">✕ {label('monthEnd.counts.differ', { n: differing.length })}</span>
              <ul className="month-end-rows">
                {(allCountsOf === month ? differing : differing.slice(0, COUNTS_SHOWN)).map((row) => (
                  <li key={row.id}>
                    <span>
                      {[formatDate(row.date, format), row.warehouseName].filter(Boolean).join(' · ')}
                      <small>{row.reason ?? label('tillCount.noReason')}</small>
                    </span>
                    <span>{found(row)}</span>
                  </li>
                ))}
              </ul>
              {allCountsOf !== month && differing.length > COUNTS_SHOWN && (
                <button type="button" className="link-button" onClick={() => setAllCountsOf(month)}>
                  {label('monthEnd.counts.all', { n: differing.length })}
                </button>
              )}
            </li>
          ))}
      </ul>
      {!busy && month && withheld && <p className="month-end-note">{label('monthEnd.withheld')}</p>}
    </section>
  )
}
