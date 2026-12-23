import { useState } from 'react'
import { useIntl } from 'react-intl'
import { DocumentDialog } from '../documents/DocumentDialog'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { PeriodPopover } from '../journal/JournalFilters'
import { ALL_TIME, type PeriodChoice } from '../journal/period'
import { ReportFrame } from '../reporting/ReportFrame'
import { CARD_LIMIT, getAccountCard, getEntry, listAccounts } from './api'
import { ReadFailure } from './ReadFailure'
import { sourceTypeName } from './sourceType'
import { useRead } from './useRead'
import { EmptyState, Skeleton } from '../components/states'
import { usePeriodRange } from '../today'

/**
 * The account card: every journal line of one account in a period, oldest first, and the whole entry behind each one.
 * Read only. The ledger has no list of all entries, so the journal is read one account at a time.
 */
export function AccountCard() {
  const intl = useIntl()
  const format = useDisplayFormat()
  const [code, setCode] = useState('')
  const [period, setPeriod] = useState<PeriodChoice>(ALL_TIME)
  const [entryId, setEntryId] = useState<string | null>(null)

  const range = usePeriodRange(period)
  const backwards = range.from !== null && range.to !== null && range.from > range.to
  const accounts = useRead('accounts', listAccounts)
  const card = useRead(code === '' || backwards ? null : JSON.stringify([code, range]), (signal) =>
    getAccountCard(code, range, signal),
  )

  const report = card.data
  const loading = accounts.loading || card.loading
  const label = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)

  return (
    <ReportFrame
      title={label('nav.item.accountCard')}
      currency={report?.currency}
      busy={loading}
      answer={report}
      rows={report?.rows.length}
      summary={[accounts.data?.filter((account) => account.code === code).map((account) => `${account.code} ${account.name}`)[0]]}
      onGenerate={() => {
        if (accounts.failure) accounts.retry()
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
      <ReadFailure failure={card.failure} failedKey="accountCard.failed" onRetry={card.retry} />
      {loading && <Skeleton />}
      {report && range.from !== null && <p className="muted">{label('trialBalance.noOpening')}</p>}
      {report && report.rows.length >= CARD_LIMIT && (
        <p role="alert" className="error">
          {label('accountCard.truncated', { n: CARD_LIMIT })}
        </p>
      )}

      {report && report.rows.length > 0 && (
        <table>
          <thead>
            <tr>
              <th>{label('journal.column.date')}</th>
              <th className="text">{label('ledger.description')}</th>
              <th className="amount">{label('movements.debit')}</th>
              <th className="amount">{label('movements.credit')}</th>
              <th className="amount">{label('ledger.runningBalance')}</th>
            </tr>
          </thead>
          <tbody>
            {report.rows.map((row, index) => (
              // One entry can put two lines on the same account, so the entry id alone does not tell rows apart.
              <tr key={`${row.entryId}:${index}`}>
                <td>{formatDate(row.date, format)}</td>
                <td className="text">
                  <button type="button" className="journal-number" onClick={() => setEntryId(row.entryId)}>
                    {row.description}
                  </button>
                </td>
                {[row.debit, row.credit, row.balance].map((amount, column) => (
                  <td key={column} className="amount">
                    <MoneyText amount={amount} currency="" />
                  </td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {code === '' && !accounts.loading && !accounts.failure && (
        <EmptyState title={label('accountCard.pick')} hint={label('accountCard.pickHint')} />
      )}
      {report && report.rows.length === 0 && (
        <EmptyState title={label(range.from !== null || range.to !== null ? 'accountCard.emptyFiltered' : 'accountCard.empty')} />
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
