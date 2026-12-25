import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDateTime } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { listUnposted } from './api'
import { ReadFailure } from './ReadFailure'
import { sourceTypeName } from './sourceType'
import { useRead } from './useRead'
import { EmptyState, Skeleton } from '../components/states'

/** The documents that are neither in the journal nor among the refused postings: something went wrong that nobody was told about. */
export function UnpostedDocuments() {
  const intl = useIntl()
  const format = useDisplayFormat()
  const unposted = useRead('', listUnposted)
  const found = unposted.data
  const label = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)

  return (
    <section className="records journal" aria-busy={unposted.loading}>
      <div className="journal-heading">
        <h2>{label('unposted.title')}</h2>
      </div>
      <p className="muted">{label('unposted.hint')}</p>

      <ReadFailure failure={unposted.failure} failedKey="unposted.failed" onRetry={unposted.retry} />
      {unposted.loading && <Skeleton />}

      {found && found.total > found.documents.length && (
        <p>{label('unposted.oldest', { shown: found.documents.length, total: found.total })}</p>
      )}
      {found && found.total > 0 && (
        <table>
          <thead>
            <tr>
              <th>{label('unposted.recorded')}</th>
              <th>{label('ledger.entry.source')}</th>
              <th>{label('unposted.number')}</th>
              <th>{label('postingFailures.sourceId')}</th>
            </tr>
          </thead>
          <tbody>
            {found.documents.map((row) => (
              <tr key={row.sourceEventId}>
                <td>{formatDateTime(row.recordedAt, format)}</td>
                <td>{sourceTypeName(intl, row.sourceType)}</td>
                <td>{row.number}</td>
                <td className="muted">{row.sourceEventId}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {found?.total === 0 && <EmptyState title={label('unposted.none')} />}
    </section>
  )
}
