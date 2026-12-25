import { useState } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDateTime } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { useProblemTitle } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import { listPostingFailures, retryPostingFailures, type RetryAllResult } from './api'
import { ReadFailure } from './ReadFailure'
import { sourceTypeName } from './sourceType'
import { useRead } from './useRead'
import { EmptyState, Skeleton } from '../components/states'

/**
 * The postings the ledger refused: what each one came from and why, so the cause can be fixed. Once it is, whoever may change the
 * ledger posts them all again with one button.
 */
export function PostingFailures() {
  const intl = useIntl()
  const format = useDisplayFormat()
  const problemTitle = useProblemTitle()
  const [withResolved, setWithResolved] = useState(false)
  const failures = useRead(String(withResolved), (signal) => listPostingFailures(!withResolved, signal))
  const rows = failures.data
  // Without it the host refuses the retry, so the button is not offered.
  const canManage = can(useAuth().user, 'ledger.manage')
  const [busy, setBusy] = useState(false)
  const [outcome, setOutcome] = useState<RetryAllResult | { problem: string } | null>(null)
  const label = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)

  async function retryAll() {
    setBusy(true)
    setOutcome(null)
    try {
      setOutcome(await retryPostingFailures())
    } catch (cause) {
      setOutcome({
        problem:
          cause instanceof ForbiddenError
            ? label('postingFailures.retryForbidden')
            : label('postingFailures.retryFailed', {
                reason: cause instanceof ProblemError ? problemTitle(cause) : cause instanceof Error ? cause.message : String(cause),
              }),
      })
    }
    setBusy(false)
    // After an error too: a run that was cut off has booked a part.
    failures.retry()
  }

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
        {canManage && (busy || rows?.some((row) => row.resolvedAt === null)) && (
          <button type="button" className="journal-button primary" disabled={busy} onClick={() => void retryAll()}>
            {label(busy ? 'postingFailures.retrying' : 'postingFailures.retryAll')}
          </button>
        )}
      </div>
      {outcome && 'problem' in outcome && <p role="alert">{outcome.problem}</p>}
      {outcome && 'total' in outcome && (
        <p role="status">{label('postingFailures.retried', { posted: outcome.posted, failed: outcome.failed })}</p>
      )}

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
