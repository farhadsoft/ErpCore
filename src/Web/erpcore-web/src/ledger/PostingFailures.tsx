import { useState } from 'react'
import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDateTime } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { listPostingFailures } from './api'
import { ReadFailure } from './ReadFailure'
import { sourceTypeName } from './sourceType'
import { useRead } from './useRead'
import { EmptyState, Skeleton } from '../components/states'

/**
 * The postings the ledger refused: what each one came from and why, so the cause can be fixed. Read only: retrying one
 * changes the books and has no screen.
 */
export function PostingFailures() {
  const intl = useIntl()
  const format = useDisplayFormat()
  const [withResolved, setWithResolved] = useState(false)
  const failures = useRead(String(withResolved), (signal) => listPostingFailures(!withResolved, signal))
  const rows = failures.data
  const label = (key: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(key), values)

  return (
    <section className="records journal" aria-busy={failures.loading}>
      <div className="journal-heading">
        <h2>{label('nav.item.postingFailures')}</h2>
      </div>
      <p className="muted">{label('postingFailures.hint')}</p>
      <div className="journal-toolbar">
        <label className="entity-picker">
          <input type="checkbox" checked={withResolved} onChange={(event) => setWithResolved(event.target.checked)} />
          {label('postingFailures.showResolved')}
        </label>
      </div>

      <ReadFailure failure={failures.failure} failedKey="postingFailures.failed" onRetry={failures.retry} />
      {failures.loading && <Skeleton />}

      {rows && rows.length > 0 && (
        <table>
          <thead>
            <tr>
              <th>{label('postingFailures.occurred')}</th>
              <th>{label('ledger.entry.source')}</th>
              <th>{label('postingFailures.error')}</th>
              <th>{label('postingFailures.sourceId')}</th>
              <th>{label('accounts.status')}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => (
              <tr key={row.id}>
                <td>{formatDateTime(row.occurredAt, format)}</td>
                <td>{sourceTypeName(intl, row.sourceType)}</td>
                <td>
                  {row.errorMessage}
                  <div className="muted">{row.errorCode}</div>
                </td>
                <td className="muted">{row.sourceEventId}</td>
                <td>
                  {row.resolvedAt
                    ? label('postingFailures.resolved', { at: formatDateTime(row.resolvedAt, format) })
                    : label('postingFailures.open')}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {rows && rows.length === 0 && (
        <EmptyState title={label(withResolved ? 'postingFailures.none' : 'postingFailures.noneOpen')} />
      )}
    </section>
  )
}
