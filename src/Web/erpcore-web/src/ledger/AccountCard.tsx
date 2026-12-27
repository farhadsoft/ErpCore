import { useLayoutEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { DocumentDialog } from '../documents/DocumentDialog'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { PeriodPopover } from '../journal/JournalFilters'
import { periodRange, THIS_MONTH, type PeriodChoice } from '../journal/period'
import { ReportFrame } from '../reporting/ReportFrame'
import { sides, units } from './amounts'
import { CARD_PAGE, getAccountCard, getEntry, listAccounts, type AccountCardReport, type CardRow } from './api'
import { Figure } from './Figure'
import { periodText } from './periodText'
import { ReadFailure } from './ReadFailure'
import { sourceTypeName } from './sourceType'
import { useRead } from './useRead'
import { Calculating, Banner, EmptyState, Skeleton } from '../components/states'
import { useCompanyDate } from '../today'

/** What the card is opened on when another screen opens it. */
export type CardChoice = { code: string; period: PeriodChoice }

/** Whether the journal moved between two pages of one card. */
function moved(first: AccountCardReport, page: AccountCardReport): boolean {
  return (
    first.lineCount !== page.lineCount ||
    first.openingBalance !== page.openingBalance ||
    first.totalDebit !== page.totalDebit ||
    first.totalCredit !== page.totalCredit ||
    first.balance !== page.balance
  )
}

/** The lines shown after the first page, and the first page they belong to. */
type More = { first: AccountCardReport; rows: CardRow[]; busy: boolean; failed: boolean }

/**
 * The account card: the opening balance, every journal line of one account in a period, oldest first, the turnover and the closing
 * balance, and the whole entry behind each line. The lines come a hundred at a time; the totals are of the whole period. Read only.
 */
export function AccountCard({ initial }: { initial?: CardChoice }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const [code, setCode] = useState(initial?.code ?? '')
  const [period, setPeriod] = useState<PeriodChoice>(initial?.period ?? THIS_MONTH)
  const [entryId, setEntryId] = useState<string | null>(null)
  const [more, setMore] = useState<More | null>(null)
  const calendar = useCompanyDate()

  const range = periodRange(period, calendar.today)
  // "This month" means nothing until the company's date is known; if it cannot be read, the screen says so and asks nothing.
  const waiting = period.kind === 'preset' && !calendar.today
  const backwards = range.from !== null && range.to !== null && range.from > range.to
  const filtered = range.from !== null || range.to !== null
  const accounts = useRead('accounts', listAccounts)
  const card = useRead(code === '' || backwards || waiting ? null : JSON.stringify([code, range]), (signal) =>
    getAccountCard(code, range, 0, signal),
  )

  const report = card.data
  // A later page belongs to the first page on screen: when that goes, its request is dropped with it. A layout effect,
  // so the old one is dropped as the new card is drawn: a plain effect could run after a press on it and drop that one.
  const pending = useRef<AbortController | null>(null)
  useLayoutEffect(() => () => pending.current?.abort(), [report])
  // The request that was read again because the journal moved, so that the screen can say why the lines are gone.
  const [reread, setReread] = useState<string | null>(null)
  const request = JSON.stringify([code, range])
  // Another account or period: the reason belongs to the card that was read again, and must not come back with it.
  if (reread !== null && reread !== request) setReread(null)
  const loading = accounts.loading || card.loading || (code !== '' && waiting && !calendar.error)
  const label = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const extra = report && more?.first === report ? more : null
  const rows = report ? [...report.rows, ...(extra?.rows ?? [])] : []
  const left = report ? report.lineCount - rows.length : 0

  async function showMore(first: AccountCardReport) {
    const shown = extra?.rows ?? []
    setMore({ first, rows: shown, busy: true, failed: false })
    const abort = new AbortController()
    pending.current = abort
    try {
      const page = await getAccountCard(code, range, rows.length, abort.signal)
      if (abort.signal.aborted) return
      if (moved(first, page)) {
        // Something was posted since the first page: the lines shown no longer add up with the next ones.
        setMore(null)
        setReread(request)
        card.retry()
        return
      }
      setMore({ first, rows: [...shown, ...page.rows], busy: false, failed: false })
    } catch {
      if (abort.signal.aborted) return
      setMore({ first, rows: shown, busy: false, failed: true })
    }
  }

  const balanceCells = (balance: string, opening = false) => {
    const { debit, credit } = sides(balance)
    const onCredit = units(balance) < 0n
    const name = (side: 'debit' | 'credit') =>
      opening ? label(`movements.${side}`) : label(side === 'debit' ? 'accountCard.balanceIsDebit' : 'accountCard.balanceIsCredit')
    return (
      <>
        <td role="cell" className="amount books-balance" data-label={name('debit')} data-empty={onCredit || undefined}>
          <Figure amount={debit} />
        </td>
        <td role="cell" className="amount books-balance" data-label={name('credit')} data-empty={!onCredit || undefined}>
          <Figure amount={credit} />
        </td>
      </>
    )
  }

  return (
    <ReportFrame
      title={label('nav.item.accountCard')}
      currency={report?.currency}
      busy={loading}
      answer={report}
      summary={[
        periodText(range, format, label),
        accounts.data?.filter((account) => account.code === code).map((account) => `${account.code} ${account.name}`)[0],
        report && label('accountCard.lines', { n: report.lineCount }),
      ]}
      onGenerate={() => {
        if (accounts.failure) accounts.retry()
        setReread(null)
        card.retry()
      }}
      parameters={
        <>
          <label className="account-pick">
            {label('movements.account')}
            <select value={code} onChange={(event) => setCode(event.target.value)}>
              <option value="">{label('accountCard.choose')}</option>
              {accounts.data?.map((account) => (
                <option key={account.code} value={account.code}>
                  {account.code} {account.name}
                </option>
              ))}
            </select>
          </label>
          <span className="journal-toolbar-end">
            <PeriodPopover value={period} onChange={setPeriod} />
          </span>
        </>
      }
    >
      {backwards && (
        <p role="alert" className="error">
          {label('trialBalance.periodOrder')}
        </p>
      )}
      <ReadFailure failure={accounts.failure} failedKey="accounts.failed" onRetry={accounts.retry} />
      {waiting && <ReadFailure failure={calendar.error} failedKey="accountCard.failed" onRetry={calendar.retry} />}
      <ReadFailure failure={card.failure} failedKey="accountCard.failed" onRetry={card.retry} />
      {loading && <Calculating />}
      {loading && <Skeleton silent />}
      {report && reread === request && <Banner role="status">{label('accountCard.reread')}</Banner>}
      {report && report.unresolvedPostingFailures > 0 && (
        <Banner role="alert">{label('trialBalance.unresolved', { n: report.unresolvedPostingFailures })}</Banner>
      )}

      {report && (report.lineCount > 0 || units(report.openingBalance) !== 0n) && (
        <table role="table" className="books books-card">
          <thead role="rowgroup">
            <tr role="row">
              <th role="columnheader">{label('journal.column.date')}</th>
              <th role="columnheader" className="text">{label('ledger.description')}</th>
              <th role="columnheader" className="amount">{label('movements.debit')}</th>
              <th role="columnheader" className="amount">{label('movements.credit')}</th>
              <th role="columnheader" className="amount">{label('accountCard.balanceDebit')}</th>
              <th role="columnheader" className="amount">{label('accountCard.balanceCredit')}</th>
            </tr>
          </thead>
          <tbody role="rowgroup">
            {range.from !== null && (
              <tr role="row" className="books-opening">
                <td role="cell" className="books-date">{formatDate(range.from, format)}</td>
                <td role="cell" className="text books-name">{label('trialBalance.opening')}</td>
                <td role="cell" className="amount" data-empty />
                <td role="cell" className="amount" data-empty />
                {balanceCells(report.openingBalance, true)}
              </tr>
            )}
            {rows.map((row, index) => (
              // One entry can put two lines on the same account, so the entry id alone does not tell rows apart.
              <tr role="row" key={`${row.entryId}:${index}`}>
                <td role="cell" className="books-date">{formatDate(row.date, format)}</td>
                <td role="cell" className="text books-name">
                  <button type="button" className="journal-number" onClick={() => setEntryId(row.entryId)}>
                    {row.description}
                  </button>
                </td>
                <td role="cell" className="amount books-turnover" data-label={label('movements.debit')} data-empty={units(row.debit) === 0n || undefined}>
                  <Figure amount={row.debit} />
                </td>
                <td role="cell" className="amount books-turnover" data-label={label('movements.credit')} data-empty={units(row.credit) === 0n || undefined}>
                  <Figure amount={row.credit} />
                </td>
                {balanceCells(row.balance)}
              </tr>
            ))}
            {left > 0 && (
              <tr role="row" className="books-more">
                <td role="cell" colSpan={6} className="text">
                  <button type="button" className="journal-button" disabled={extra?.busy} onClick={() => showMore(report)}>
                    {label('accountCard.more', { n: Math.min(left, CARD_PAGE) })}
                  </button>{' '}
                  <span className="muted">
                    {label('accountCard.showing', { shown: rows.length, total: report.lineCount })} {label('accountCard.wholePeriod')}
                  </span>
                  {extra?.failed && (
                    <p role="alert" className="error">
                      {label('accountCard.moreFailed')}
                    </p>
                  )}
                </td>
              </tr>
            )}
          </tbody>
          <tfoot role="rowgroup">
            <tr role="row" className="books-totals" data-debit={label('movements.debit')} data-credit={label('movements.credit')}>
              <th role="rowheader" scope="row" colSpan={2} className="books-name">
                {label('trialBalance.turnover')}
              </th>
              <td role="cell" className="amount" data-side="debit">
                <MoneyText amount={report.totalDebit} currency="" />
              </td>
              <td role="cell" className="amount" data-side="credit">
                <MoneyText amount={report.totalCredit} currency="" />
              </td>
              <td role="cell" data-empty />
              <td role="cell" data-empty />
            </tr>
            <tr role="row" className="books-closing">
              <th role="rowheader" scope="row" colSpan={2} className="books-name">
                {label('trialBalance.closing')}
              </th>
              <td role="cell" data-empty />
              <td role="cell" data-empty />
              <td role="cell" className="amount" data-side="debit">
                <Figure amount={sides(report.balance).debit} />
              </td>
              <td role="cell" className="amount" data-side="credit">
                <Figure amount={sides(report.balance).credit} />
              </td>
            </tr>
          </tfoot>
        </table>
      )}
      {report && left > 0 && (
        <p className="books-print-note">{label('accountCard.printPart', { shown: rows.length, total: report.lineCount })}</p>
      )}
      {code === '' && !accounts.loading && !accounts.failure && (
        <EmptyState title={label('accountCard.pick')} hint={label('accountCard.pickHint')} />
      )}
      {report && report.lineCount === 0 && units(report.openingBalance) === 0n && (
        <EmptyState title={label(filtered ? 'accountCard.emptyFiltered' : 'accountCard.empty')} />
      )}

      {entryId !== null && <EntryDialog id={entryId} onClose={() => setEntryId(null)} />}
    </ReportFrame>
  )
}

/** One journal entry with all its lines, as the ledger holds it. */
function EntryDialog({ id, onClose }: { id: string; onClose: () => void }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const entry = useRead(id, (signal) => getEntry(id, signal))
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const data = entry.data

  return (
    <DocumentDialog title={label('ledger.entry.title')} onClose={onClose}>
      <ReadFailure failure={entry.failure} failedKey="ledger.entry.failed" onRetry={entry.retry} />
      {entry.loading && <Skeleton />}
      {data && (
        <>
          <p>{formatDate(data.date, format)}</p>
          <p className="muted">{sourceTypeName(intl, data.sourceType)}</p>
          <p>{data.description}</p>
          {data.reversesEntryId && <p className="muted">{label('ledger.entry.reversal')}</p>}
          <table>
            <thead>
              <tr>
                <th>{label('movements.account')}</th>
                <th className="amount">{label('movements.debit')}</th>
                <th className="amount">{label('movements.credit')}</th>
              </tr>
            </thead>
            <tbody>
              {data.lines.map((line) => (
                <tr key={line.lineNo}>
                  <td>
                    {line.accountCode} {line.accountName}
                  </td>
                  <td className="amount">
                    <MoneyText amount={line.debit} currency="" />
                  </td>
                  <td className="amount">
                    <MoneyText amount={line.credit} currency="" />
                  </td>
                </tr>
              ))}
            </tbody>
            <tfoot>
              <tr>
                <th scope="row">{label('trialBalance.total')}</th>
                <td className="amount">
                  <MoneyText amount={data.totalDebit} currency={data.currency} />
                </td>
                <td className="amount">
                  <MoneyText amount={data.totalCredit} currency={data.currency} />
                </td>
              </tr>
            </tfoot>
          </table>
        </>
      )}
      <div className="modal-actions">
        <button type="button" className="journal-button" onClick={onClose}>
          {label('movements.close')}
        </button>
      </div>
    </DocumentDialog>
  )
}
