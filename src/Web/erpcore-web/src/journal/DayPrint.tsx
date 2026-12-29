import { useEffect, useEffectEvent, useState } from 'react'
import { useIntl } from 'react-intl'
import type { SessionUser } from '../auth/session'
import { PrintNotices, type PrintTexts } from '../documents/PrintNotices'
import { PrintedAt, PrintLines, PrintSheet, PrintSignatures } from '../documents/PrintSheet'
import { usePrintSheet } from '../documents/usePrintSheet'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatAmount, formatDate, formatMoney, formatTime } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { useCompanyHead, type CompanyHead } from '../settings/useCompanyHead'
import { LINES } from '../tills/dayFigures'
import { opposite } from '../tills/TillAfter'
import { amountsOf, COLUMNS, isZero, METHODS, sumOf } from './dayFigures'
import { PAYMENT_METHODS } from './paymentText'
import { readDaySheet, type DaySheet } from './readDaySheet'

const TEXTS: PrintTexts = { waiting: 'dayTotal.print.waiting', notReady: 'dayTotal.print.notReady', failed: 'dayTotal.print.failed' }

type Props = {
  user: SessionUser
  shop: { id: string; name: string }
  /** The date picked; empty for the company's today. */
  date: string
  /** The company's today; empty until it is known. */
  today: string
  /** Printed, or given up. */
  onDone: () => void
}

/** The end of one shop's day on paper (ERPCO-772, drawn in ERPCO-773). It prints as soon as it is read; if it cannot be, it says so. */
export function DayPrint({ user, shop, date, today, onDone }: Props) {
  const isToday = !date || date === today
  const [sheet, setSheet] = useState<DaySheet | null>(null)
  const [failed, setFailed] = useState(false)
  const company = useCompanyHead()
  const job = usePrintSheet({ state: failed ? 'failed' : sheet && company ? 'ready' : 'loading', atOnce: true })

  useEffect(() => {
    const abort = new AbortController()
    readDaySheet(user, date, today, shop.id, abort.signal).then(
      (read) => !abort.signal.aborted && setSheet(read),
      () => !abort.signal.aborted && setFailed(true),
    )
    return () => abort.abort()
    // One sheet is of one press, however often its screen is drawn.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  // Left in the page, it would take the place of whatever is printed next.
  const over = !job.waiting && !job.refused && !job.printedAt
  const done = useEffectEvent(onDone)
  useEffect(() => {
    if (over) done()
  }, [over])

  return (
    <>
      <PrintNotices job={job} texts={TEXTS} />
      {job.printedAt && sheet && company && (
        <DayPaper sheet={sheet} shop={shop.name} isToday={isToday} company={company} printedAt={job.printedAt} />
      )}
    </>
  )
}

type PaperProps = { sheet: DaySheet; shop: string; isToday: boolean; company: CompanyHead; printedAt: Date }

function DayPaper({ sheet: { totals, till, unpaid, cashier }, shop, isToday, company, printedAt }: PaperProps) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const text = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const date = formatDate(totals.date, format)
  // The sheet is in the company's currency; only another one is named.
  const money = (amount: string, currency: string) =>
    currency === totals.currency ? formatAmount(amount, format) : formatMoney(amount, currency, format)

  const end = (
    <>
      <PrintSignatures labels={['dayTotal.print.handedOver', 'transit.print.receivedBy']} />
      <PrintedAt at={printedAt} />
    </>
  )

  return (
    <PrintSheet
      className="day-print"
      title={text('dayTotal.print.title')}
      number={null}
      date={date}
      time={isToday ? formatTime(printedAt.toISOString(), format) : undefined}
      company={company}
    >
      <dl>
        <div>
          <dt>{text('payment.till')}</dt>
          <dd>{shop}</dd>
        </div>
        <div>
          <dt>{text('members.role.cashier')}</dt>
          <dd>{cashier}</dd>
        </div>
      </dl>
      {till && (
        <>
          <h2>{text('dayTotal.print.cash')}</h2>
          <table className="print-lines">
            <colgroup>
              <col />
              <col style={{ width: '40mm' }} />
            </colgroup>
            <tbody>
              {LINES.map(({ figure, label, out }) => (
                <tr key={figure}>
                  <td>{text(label)}</td>
                  <td className="amount">{formatAmount(out ? opposite(till[figure]) : till[figure], format)}</td>
                </tr>
              ))}
              <tr className="print-total print-day-now">
                <td>{text('dayTotal.inTill')}</td>
                <td className="amount">{formatMoney(till.now, till.currency, format)}</td>
              </tr>
            </tbody>
          </table>
        </>
      )}
      <table className="print-lines">
        <colgroup>
          <col />
          {COLUMNS.map(([column]) => (
            <col key={column} style={{ width: '33mm' }} />
          ))}
        </colgroup>
        <thead>
          <tr>
            <th>{text('payment.method')}</th>
            {COLUMNS.map(([column, label]) => (
              <th key={column} className="amount">
                {text(label)}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {[...METHODS, null].map((method) => {
            const amounts = method ? amountsOf(totals[method]) : sumOf(METHODS.map((each) => totals[each]))
            return (
              <tr key={method} className={method ? undefined : 'print-total'}>
                <td>{text(method ? PAYMENT_METHODS[method] : 'dayTotal.total')}</td>
                {COLUMNS.map(([column]) => (
                  <td key={column} className="amount">
                    {amounts[column] === null ? text('sales.missing') : formatAmount(amounts[column], format)}
                  </td>
                ))}
              </tr>
            )
          })}
        </tbody>
      </table>
      {till && (
        <div className="print-day-count">
          {(['dayTotal.print.counted', 'count.difference'] as const).map((label) => (
            <p key={label}>
              {text(label)}:<span />
            </p>
          ))}
        </div>
      )}
      {unpaid.invoices.length === 0 ? (
        <div className="print-end">
          <p className="print-comment">{text(isToday ? 'dayTotal.unpaid.noneToday' : 'dayTotal.unpaid.noneDate', { date })}</p>
          {end}
        </div>
      ) : (
        <>
          <h2>{text(isToday ? 'dayTotal.print.unpaidToday' : 'dayTotal.print.unpaidDate', { date })}</h2>
          <PrintLines
            columns={[
              { label: text('dayTotal.print.invoice'), width: 30 },
              { label: text('sales.column.buyer') },
              { label: text('journal.column.amount'), width: 24, amount: true },
              { label: text('structure.paid'), width: 24, amount: true },
              { label: text('dayTotal.unpaid.left'), width: 24, amount: true },
            ]}
            rows={unpaid.invoices.map((invoice) => [
              invoice.number,
              <>
                {invoice.customerName}
                {/* Without it amount less paid would not be what is left. */}
                {!isZero(invoice.credited) && (
                  <span className="print-note">
                    {text('structure.credited')}: {money(opposite(invoice.credited), invoice.currency)}
                  </span>
                )}
              </>,
              money(invoice.amount, invoice.currency),
              money(invoice.paid, invoice.currency),
              money(invoice.outstanding, invoice.currency),
            ])}
            total={
              <div className="print-sums">
                <span>{text('print.lines', { n: unpaid.invoices.length })}</span>
                <strong>{unpaid.totals.map((total) => money(total.amount, total.currency)).join(' · ')}</strong>
              </div>
            }
            end={end}
          />
        </>
      )}
    </PrintSheet>
  )
}
