import { useEffect, useId, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { message, type MessageKey } from '../i18n/locale'
import { useProblemTitle } from '../i18n/useProblemTitle'
import { listPostingFailures } from '../ledger/api'
import { ProblemError } from '../metadata/api'
import { getCalendar, saveClosedUntil } from './api'

/** The day before a `yyyy-MM-dd` day. */
const dayBefore = (day: string) => new Date(Date.parse(`${day}T00:00:00Z`) - 86_400_000).toISOString().slice(0, 10)

/**
 * The last closed day of the company's books (GH #786). Stored by its own button, not on every keystroke in the date box. A date box
 * reads as empty while a date is only partly typed, so an empty box is never saved: reopening everything has a button of its own.
 */
export function ClosedUntilSetting() {
  const intl = useIntl()
  const heading = useId()
  const hint = useId()
  const t = (id: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(id), values)
  const { user } = useAuth()
  const problemTitle = useProblemTitle()
  const [calendar, setCalendar] = useState<{ today: string; closedUntil: string } | null>(null)
  const [draft, setDraft] = useState('')
  const [unresolved, setUnresolved] = useState(false)
  const [busy, setBusy] = useState(false)
  const [reopening, setReopening] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const seesLedger = can(user, 'ledger.read')

  useEffect(() => {
    const abort = new AbortController()
    getCalendar(abort.signal).then(
      (answer) => {
        if (abort.signal.aborted) return
        setCalendar({ today: answer.today, closedUntil: answer.closedUntil ?? '' })
        setDraft(answer.closedUntil ?? '')
      },
      () => {},
    )
    return () => abort.abort()
  }, [])

  useEffect(() => {
    if (!seesLedger) return
    const abort = new AbortController()
    // A warning only: when it cannot be read, the date can still be saved.
    listPostingFailures(true, abort.signal).then(
      (failures) => !abort.signal.aborted && setUnresolved(failures.length > 0),
      () => {},
    )
    return () => abort.abort()
  }, [seesLedger])

  async function save(day: string) {
    setBusy(true)
    setError(null)
    try {
      await saveClosedUntil(day || null)
      setCalendar((now) => now && { ...now, closedUntil: day })
      setDraft(day)
    } catch (cause) {
      const forbidden = cause instanceof Error && cause.name === 'ForbiddenError'
      const reason =
        cause instanceof ProblemError ? problemTitle(cause) : cause instanceof Error ? cause.message : String(cause)
      setError(forbidden ? t('settings.forbidden') : t('settings.saveError', { reason }))
    } finally {
      setBusy(false)
    }
  }

  if (calendar === null) return null
  const manages = can(user, 'identity.company.manage')

  return (
    <section className="settings-logo" aria-labelledby={heading}>
      <h3 id={heading}>{t('settings.company.closedUntil')}</h3>
      {error && (
        <p role="alert" className="error">
          {error}
        </p>
      )}
      {unresolved && <p role="status">{t('settings.company.closedUntil.unresolved')}</p>}
      <input
        type="date"
        aria-labelledby={heading}
        aria-describedby={hint}
        value={draft}
        max={calendar.today ? dayBefore(calendar.today) : undefined}
        disabled={busy || !manages}
        onChange={(event) => setDraft(event.target.value)}
      />
      <button
        type="button"
        className="journal-button"
        disabled={busy || !manages || !draft || draft === calendar.closedUntil}
        onClick={() => void save(draft)}
      >
        {t('settings.company.closedUntil.save')}
      </button>
      {calendar.closedUntil && (
        <button type="button" className="journal-button" disabled={busy || !manages} onClick={() => setReopening(true)}>
          {t('settings.company.closedUntil.reopen')}
        </button>
      )}
      <p id={hint} className="muted settings-hint">
        {t('settings.company.closedUntil.hint')}
      </p>
      {reopening && (
        <ConfirmDialog
          title={t('settings.company.closedUntil.reopen')}
          message={t('settings.company.closedUntil.reopenAsk')}
          confirmLabel={t('journal.confirm.yes')}
          cancelLabel={t('journal.confirm.no')}
          onConfirm={() => {
            setReopening(false)
            void save('')
          }}
          onCancel={() => setReopening(false)}
        />
      )}
    </section>
  )
}
