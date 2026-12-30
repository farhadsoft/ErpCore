import { useState, type ReactNode, type Ref } from 'react'
import { useIntl, type IntlShape } from 'react-intl'
import { useDisplayFormat } from '../../i18n/displayFormat'
import { formatDateTime } from '../../i18n/format'
import { message } from '../../i18n/locale'
import { ForbiddenError } from '../../auth/apiFetch'
import { traceIdOfCause } from '../../auth/problem'
import { ProblemError } from '../../metadata/api'

/** The one set of empty, loading, error, no-permission and read-only states (ERPCO-333). */

/** The code shown in the technical details: the problem's code or status, never a server message. */
function errorCode(cause: unknown): string | null {
  if (cause instanceof ProblemError) return cause.code ?? `HTTP ${cause.status}`
  if (cause instanceof ForbiddenError) return cause.code ?? 'HTTP 403'
  // `fetch` rejects with a TypeError when no answer came back.
  return cause instanceof TypeError ? 'NETWORK' : null
}

function ErrorDetails({ cause }: { cause: unknown }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  // The notice mounts when the failure arrives, so this is when it happened.
  const [at] = useState(() => new Date().toISOString())
  const code = errorCode(cause)
  const time = formatDateTime(at, format)
  const traceId = traceIdOfCause(cause)
  const [copied, setCopied] = useState(false)
  // The number only, as text: the clipboard may be missing or refuse, and then the number is still on the screen to read out.
  const copy = () => {
    if (traceId === undefined) return
    void navigator.clipboard?.writeText(traceId).then(
      () => setCopied(true),
      () => undefined,
    )
  }

  return (
    <details className="state-details">
      <summary>{intl.formatMessage(message('state.details'))}</summary>
      <p>{code ? intl.formatMessage(message('state.details.code'), { code, time }) : time}</p>
      {traceId !== undefined && (
        <>
          <p>
            {intl.formatMessage(message('state.details.reference'), { id: traceId })}{' '}
            <button type="button" className="inline-action" onClick={copy}>
              {intl.formatMessage(message(copied ? 'state.details.copied' : 'state.details.copy'))}
            </button>
          </p>
          <p className="muted">{intl.formatMessage(message('state.details.support'))}</p>
        </>
      )}
    </details>
  )
}

/**
 * A failed read: what happened, a retry where the read can be tried again, and the code and time for support. A server busy
 * with another large report is not a fault, so it is a quiet hint; too much data is not asked for again (ERPCO-746).
 */
export function LoadError({ text, onRetry, cause }: { text: string; onRetry?: () => void; cause?: unknown }) {
  const intl = useIntl()
  const code = cause instanceof ProblemError ? cause.code : undefined
  const busy = code === 'app.report_busy'

  return (
    <div className={busy ? 'state-banner state-busy' : 'error state-error'}>
      {/* The sentence and its retry are announced; the details under it are not read out. */}
      <p role={busy ? 'status' : 'alert'}>
        <span>{text}</span>
        {onRetry && code !== 'app.report_too_large' && (
          <button type="button" className="inline-action" onClick={onRetry}>
            {intl.formatMessage(message('journal.retry'))}
          </button>
        )}
      </p>
      {cause !== undefined && cause !== null && <ErrorDetails cause={cause} />}
    </div>
  )
}

/** What a user without the permission sees instead of the section: no retry, since asking again changes nothing. */
export function NoPermission({ text, onRetry }: { text: string; onRetry?: () => void }) {
  const intl = useIntl()

  return (
    <div className="state-forbidden">
      <p className="state-title">{intl.formatMessage(message('state.forbidden.title'))}</p>
      <p role="alert">{text}</p>
      <p className="muted">{intl.formatMessage(message('state.forbidden.hint'))}</p>
      {onRetry && (
        <button type="button" className="journal-button" onClick={onRetry}>
          {intl.formatMessage(message('journal.retry'))}
        </button>
      )}
    </div>
  )
}

/** A report on its way, said in words: a large one may wait its turn behind another (ERPCO-746). */
export function Calculating() {
  const intl = useIntl()

  return (
    <p role="status" className="muted">
      {intl.formatMessage(message('dashboard.loading'))}
    </p>
  )
}

/**
 * Rows on their way: the toolbar above stays, and only this waits. The words are for screen readers; `silent` where a line
 * above already says them.
 */
export function Skeleton({ silent }: { silent?: boolean }) {
  const intl = useIntl()

  return (
    <div className="state-skeleton" role={silent ? undefined : 'status'} aria-hidden={silent || undefined}>
      {!silent && <span className="visually-hidden">{intl.formatMessage(message('sales.list.loading'))}</span>}
      {[0, 1, 2, 3, 4].map((row) => (
        <span key={row} className="state-bar" aria-hidden="true" />
      ))}
    </div>
  )
}

/** Nothing to show: what that means, and what to do about it. */
export function EmptyState({ title, hint, children }: { title: string; hint?: string; children?: ReactNode }) {
  return (
    <div className="state-empty">
      <p className="state-title">{title}</p>
      {hint && <p className="muted">{hint}</p>}
      {children && <div className="state-actions">{children}</div>}
    </div>
  )
}

/** A warning above a document or a report. It only says something: nothing under it is blocked. */
export function Banner({
  role = 'status',
  ref,
  className,
  children,
}: {
  role?: 'status' | 'alert'
  className?: string
  ref?: Ref<HTMLDivElement>
  children: ReactNode
}) {
  return (
    <div ref={ref} role={role} className={className ? `state-banner ${className}` : 'state-banner'}>
      {children}
    </div>
  )
}

/** Why a document's fields are closed. */
export function LockedNotice({ children }: { children: ReactNode }) {
  return <p className="state-locked">{children}</p>
}

/** A save that failed: the reason, and that the form still holds what was entered. */
export function saveFailure(intl: IntlShape, reason: string, line?: number): string {
  const said = intl.formatMessage(message(line === undefined ? 'form.error' : 'form.error.line'), { reason, line })
  return `${said} ${intl.formatMessage(message('state.save.kept'))}`
}
