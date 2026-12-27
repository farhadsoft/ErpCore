import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatAmount } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { PeriodPopover } from '../journal/JournalFilters'
import { ALL_TIME, periodRange, THIS_MONTH, type PeriodChoice } from '../journal/period'
import { ReportFrame } from '../reporting/ReportFrame'
import { units, sides } from './amounts'
import { getTrialBalance, type TrialBalance as Report } from './api'
import { Calculating, Banner, EmptyState, Skeleton } from '../components/states'
import { Figure } from './Figure'
import { periodText } from './periodText'
import { ReadFailure } from './ReadFailure'
import { useWindowState } from '../components/windowContext'
import { useCompanyDate } from '../today'

type Loaded = { key: string; report: Report | null; failure: unknown }

const COLUMNS = ['opening', 'turnover', 'closing'] as const

type Column = (typeof COLUMNS)[number]

/** The totals row, debit and credit of each column, as the server summed them. */
function totals(report: Report): Record<Column, { debit: string; credit: string }> {
  return {
    opening: { debit: report.totalOpeningDebit, credit: report.totalOpeningCredit },
    turnover: { debit: report.totalDebit, credit: report.totalCredit },
    closing: { debit: report.totalClosingDebit, credit: report.totalClosingCredit },
  }
}

/**
 * The trial balance: each account's opening balance, turnover and closing balance over a period, exactly as the ledger answers.
 * The server sums the closing balance on its own, so the check under the totals can fail.
 */
export function TrialBalance({ onOpenAccount }: { onOpenAccount?: (code: string, period: PeriodChoice) => void }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { visit } = useWindowState()
  const [period, setPeriod] = useState<PeriodChoice>(THIS_MONTH)
  const [attempt, setAttempt] = useState(0)
  const [loaded, setLoaded] = useState<Loaded | null>(null)
  const calendar = useCompanyDate()

  const range = periodRange(period, calendar.today)
  // "This month" means nothing until the company's date is known; if it cannot be read, the screen says so and asks nothing.
  const waiting = period.kind === 'preset' && !calendar.today
  const backwards = range.from !== null && range.to !== null && range.from > range.to
  const filtered = range.from !== null || range.to !== null
  // An answer counts only for the request on screen: until it arrives the screen is loading.
  const key = JSON.stringify([range, attempt])
  const current = !waiting && loaded?.key === key ? loaded : null

  useEffect(() => {
    if (backwards || waiting) return
    const abort = new AbortController()
    getTrialBalance(range, abort.signal).then(
      (report) => !abort.signal.aborted && setLoaded({ key, report, failure: null }),
      (failure: unknown) => !abort.signal.aborted && setLoaded({ key, report: null, failure }),
    )
    return () => abort.abort()
    // `key` is the request: the range object is new on every render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, backwards, waiting, visit])

  const report = backwards ? null : (current?.report ?? null)
  const failure = backwards ? null : (current?.failure ?? null)
  const loading = !backwards && !current && !(waiting && calendar.error)
  const label = (id: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(id), values)
  const amount = (value: string) => formatAmount(value, format)

  const columnName: Record<Column, string> = {
    opening: label('trialBalance.opening'),
    turnover: label('trialBalance.turnover'),
    closing: label('trialBalance.closing'),
  }
  const total = report && totals(report)
  const unequal = total ? COLUMNS.filter((column) => units(total[column].debit) !== units(total[column].credit)) : []
  const unrolled =
    report?.rows.filter(
      (row) => units(row.openingBalance) + units(row.debit) - units(row.credit) !== units(row.closingBalance),
    ) ?? []

  return (
    <ReportFrame
      title={label('nav.item.trialBalance')}
      currency={report?.currency}
      busy={loading}
      answer={report}
      summary={[
        periodText(range, format, label),
        report && label('trialBalance.accounts', { n: report.rows.length }),
      ]}
      onGenerate={() => setAttempt((previous) => previous + 1)}
      parameters={
        <span className="journal-toolbar-end">
          <PeriodPopover value={period} onChange={setPeriod} />
        </span>
      }
    >
      {backwards && (
        <p role="alert" className="error">
          {label('trialBalance.periodOrder')}
        </p>
      )}
      {waiting && <ReadFailure failure={calendar.error} failedKey="trialBalance.failed" onRetry={calendar.retry} />}
      <ReadFailure failure={failure} failedKey="trialBalance.failed" onRetry={() => setAttempt(attempt + 1)} />
      {loading && <Calculating />}
      {loading && <Skeleton silent />}
      {report && report.unresolvedPostingFailures > 0 && (
        <Banner role="alert">{label('trialBalance.unresolved', { n: report.unresolvedPostingFailures })}</Banner>
      )}
      {report && report.rows.length > 0 && unequal.length === 0 && unrolled.length === 0 && (
        <p className="books-agree">✓ {label('trialBalance.agree')}</p>
      )}
      {total && (unequal.length > 0 || unrolled.length > 0) && (
        <div role="alert" className="books-disagree">
          <strong>{label('trialBalance.disagree')}</strong>
          {unequal.map((column) => (
            <p key={column}>
              {label('trialBalance.unequal', {
                column: columnName[column],
                debit: amount(total[column].debit),
                credit: amount(total[column].credit),
              })}
            </p>
          ))}
          {unrolled.length > 0 && (
            <p>{label('trialBalance.unrolled', { accounts: unrolled.map((row) => row.code).join(', ') })}</p>
          )}
          <p>{label('trialBalance.tellSupport')}</p>
        </div>
      )}

      {report && total && report.rows.length > 0 && (
        <table role="table" className="books books-trial">
          <thead role="rowgroup">
            <tr role="row">
              <th role="columnheader" rowSpan={2}>{label('movements.account')}</th>
              {COLUMNS.map((column) => (
                <th role="columnheader" key={column} colSpan={2} scope="colgroup" className="books-group">
                  {columnName[column]}
                </th>
              ))}
            </tr>
            <tr role="row">
              {COLUMNS.flatMap((column) => [
                <th role="columnheader" key={`${column}-debit`} className="amount">
                  {label('movements.debit')}
                </th>,
                <th role="columnheader" key={`${column}-credit`} className="amount">
                  {label('movements.credit')}
                </th>,
              ])}
            </tr>
          </thead>
          <tbody role="rowgroup">
            {report.rows.map((row) => {
              const values: Record<Column, { debit: string; credit: string }> = {
                opening: sides(row.openingBalance),
                turnover: { debit: row.debit, credit: row.credit },
                closing: sides(row.closingBalance),
              }
              return (
                <tr role="row" key={row.code} data-debit={label('movements.debit')} data-credit={label('movements.credit')}>
                  <td role="cell" className="books-name">
                    {onOpenAccount ? (
                      <button type="button" className="journal-number" onClick={() => onOpenAccount(row.code, period)}>
                        {row.code}
                      </button>
                    ) : (
                      row.code
                    )}{' '}
                    {row.name}
                  </td>
                  {COLUMNS.flatMap((column) => [
                    <td role="cell" key={`${column}-debit`} className="amount" data-side="debit" data-label={columnName[column]}>
                      <Figure amount={values[column].debit} />
                    </td>,
                    <td role="cell" key={`${column}-credit`} className="amount" data-side="credit">
                      <Figure amount={values[column].credit} />
                    </td>,
                  ])}
                </tr>
              )
            })}
          </tbody>
          <tfoot role="rowgroup">
            <tr role="row" data-debit={label('movements.debit')} data-credit={label('movements.credit')}>
              <th role="rowheader" scope="row" className="books-name">
                {label('trialBalance.total')}
              </th>
              {COLUMNS.flatMap((column) =>
                (['debit', 'credit'] as const).map((side) => (
                  <td role="cell"
                    key={`${column}-${side}`}
                    className={unequal.includes(column) ? 'amount books-unequal' : 'amount'}
                    data-side={side}
                    data-label={side === 'debit' ? columnName[column] : undefined}
                  >
                    <MoneyText amount={total[column][side]} currency="" />
                  </td>
                )),
              )}
            </tr>
          </tfoot>
        </table>
      )}
      {report && report.rows.length === 0 && (
        <EmptyState title={label(filtered ? 'trialBalance.emptyFiltered' : 'trialBalance.empty')}>
          {filtered && (
            <button type="button" className="journal-button" onClick={() => setPeriod(ALL_TIME)}>
              {label('journal.empty.clear')}
            </button>
          )}
        </EmptyState>
      )}
    </ReportFrame>
  )
}
