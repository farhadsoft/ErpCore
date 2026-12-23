import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { MoneyText } from '../i18n/displayFormat'
import { message } from '../i18n/locale'
import { PeriodPopover } from '../journal/JournalFilters'
import { ALL_TIME, type PeriodChoice } from '../journal/period'
import { ReportFrame } from '../reporting/ReportFrame'
import { getTrialBalance, type TrialBalance as Report } from './api'
import { Banner, EmptyState, Skeleton } from '../components/states'
import { ReadFailure } from './ReadFailure'
import { useWindowState } from '../components/windowContext'
import { usePeriodRange } from '../today'

type Loaded = { key: string; report: Report | null; failure: unknown }

/**
 * The trial balance: each account's debit, credit and their difference over a period, exactly as the ledger answers.
 * The response has no opening balance, so none is shown or worked out here; with a start date the screen says so.
 */
export function TrialBalance() {
  const intl = useIntl()
  const { visit } = useWindowState()
  const [period, setPeriod] = useState<PeriodChoice>(ALL_TIME)
  const [attempt, setAttempt] = useState(0)
  const [loaded, setLoaded] = useState<Loaded | null>(null)

  const range = usePeriodRange(period)
  const backwards = range.from !== null && range.to !== null && range.from > range.to
  const filtered = range.from !== null || range.to !== null
  // An answer counts only for the request on screen: until it arrives the screen is loading.
  const key = JSON.stringify([range, attempt])
  const current = loaded?.key === key ? loaded : null

  useEffect(() => {
    if (backwards) return
    const abort = new AbortController()
    getTrialBalance(range, abort.signal).then(
      (report) => !abort.signal.aborted && setLoaded({ key, report, failure: null }),
      (failure: unknown) => !abort.signal.aborted && setLoaded({ key, report: null, failure }),
    )
    return () => abort.abort()
    // `key` is the request: the range object is new on every render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, backwards, visit])

  const report = backwards ? null : (current?.report ?? null)
  const failure = backwards ? null : (current?.failure ?? null)
  const loading = !backwards && !current

  return (
    <ReportFrame
      title={intl.formatMessage(message('nav.item.trialBalance'))}
      currency={report?.currency}
      busy={loading}
      answer={report}
      rows={report?.rows.length}
      onGenerate={() => setAttempt((previous) => previous + 1)}
      parameters={
        <span className="journal-toolbar-end">
          <PeriodPopover value={period} onChange={setPeriod} />
        </span>
      }
    >

      {backwards && (
        <p role="alert" className="error">
          {intl.formatMessage(message('trialBalance.periodOrder'))}
        </p>
      )}
      <ReadFailure failure={failure} failedKey="trialBalance.failed" onRetry={() => setAttempt(attempt + 1)} />
      {loading && <Skeleton />}
      {report && report.unresolvedPostingFailures > 0 && (
        <Banner role="alert">
          {intl.formatMessage(message('trialBalance.unresolved'), { n: report.unresolvedPostingFailures })}
        </Banner>
      )}
      {report && range.from !== null && <p className="muted">{intl.formatMessage(message('trialBalance.noOpening'))}</p>}

      {report && report.rows.length > 0 && (
        <table>
          <thead>
            <tr>
              <th>{intl.formatMessage(message('movements.account'))}</th>
              <th className="amount">{intl.formatMessage(message('movements.debit'))}</th>
              <th className="amount">{intl.formatMessage(message('movements.credit'))}</th>
              <th className="amount">{intl.formatMessage(message('trialBalance.difference'))}</th>
            </tr>
          </thead>
          <tbody>
            {report.rows.map((row) => (
              <tr key={row.code}>
                <td>
                  {row.code} {row.name}
                </td>
                {[row.debit, row.credit, row.balance].map((amount, index) => (
                  <td key={index} className="amount">
                    <MoneyText amount={amount} currency="" />
                  </td>
                ))}
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr>
              <th scope="row">{intl.formatMessage(message('trialBalance.total'))}</th>
              <td className="amount">
                <MoneyText amount={report.totalDebit} currency="" />
              </td>
              <td className="amount">
                <MoneyText amount={report.totalCredit} currency="" />
              </td>
              <td />
            </tr>
          </tfoot>
        </table>
      )}
      {report && report.rows.length === 0 && (
        <EmptyState title={intl.formatMessage(message(filtered ? 'trialBalance.emptyFiltered' : 'trialBalance.empty'))}>
          {filtered && (
            <button type="button" className="journal-button" onClick={() => setPeriod(ALL_TIME)}>
              {intl.formatMessage(message('journal.empty.clear'))}
            </button>
          )}
        </EmptyState>
      )}
    </ReportFrame>
  )
}
