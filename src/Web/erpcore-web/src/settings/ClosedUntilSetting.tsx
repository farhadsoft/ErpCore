import { useEffect, useId, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { listPostingFailures } from '../ledger/api'
import { getCalendar, saveClosedUntil } from './api'

/** The day before a `yyyy-MM-dd` day. */
const dayBefore = (day: string) => new Date(Date.parse(`${day}T00:00:00Z`) - 86_400_000).toISOString().slice(0, 10)

/**
 * The last closed day of the company's books (GH #786). Stored by its own button, not on every keystroke in the date box. A date box
 * reads as empty while a date is only partly typed, so an empty box is never saved: reopening everything has a button of its own.
 * Moving the date back opens days again, so it asks first, as reopening everything does.
 */
export function ClosedUntilSetting() {
  const intl = useIntl()
  const heading = useId()
  const hint = useId()
  const t = (id: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(id), values)
  const { user } = useAuth()
  const reasonOf = useReason()
  const format = useDisplayFormat()
  const [calendar, setCalendar] = useState<{ today: string; closedUntil: string } | null>(null)
  const [draft, setDraft] = useState('')
  const [unresolved, setUnresolved] = useState(false)
  const [busy, setBusy] = useState(false)
  const [reopening, setReopening] = useState(false)
  const [movingBack, setMovingBack] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [justSaved, setJustSaved] = useState(false)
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

  function fail(cause: unknown) {
    const forbidden = cause instanceof Error && cause.name === 'ForbiddenError'
    const reason = reasonOf(cause)
    setError(forbidden ? t('settings.forbidden') : t('settings.saveError', { reason }))
  }

  /** Back or forward is decided by the date stored now: somebody else may have moved it since this page read it. */
  async function askOrSave() {
    setBusy(true)
    setJustSaved(false)
    setError(null)
    try {
      const stored = (await getCalendar()).closedUntil ?? ''
      setCalendar((now) => now && { ...now, closedUntil: stored })
      if (draft < stored) setMovingBack(true)
      else await save(draft)
    } catch (cause) {
      fail(cause)
    } finally {
      setBusy(false)
    }
  }

  async function save(day: string) {
    setBusy(true)
    setJustSaved(false)
    setError(null)
    try {
      await saveClosedUntil(day || null)
      setCalendar((now) => now && { ...now, closedUntil: day })
      setDraft(day)
      setJustSaved(true)
    } catch (cause) {
      fail(cause)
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
      <div className="settings-row">
        <input
          type="date"
          aria-labelledby={heading}
          aria-describedby={hint}
          value={draft}
          max={calendar.today ? dayBefore(calendar.today) : undefined}
          disabled={busy || !manages}
          onChange={(event) => {
            setJustSaved(false)
            setDraft(event.target.value)
          }}
        />
        <button
          type="button"
          className="journal-button"
          disabled={busy || !manages || !draft || draft === calendar.closedUntil}
          onClick={() => void askOrSave()}
        >
          {t('settings.company.closedUntil.save')}
        </button>
        {calendar.closedUntil && (
          <button type="button" className="journal-button" disabled={busy || !manages} onClick={() => setReopening(true)}>
            {t('settings.company.closedUntil.reopen')}
          </button>
        )}
        <span role="status">
          {justSaved ? t('settings.saved') : ''}
        </span>
      </div>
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
      {movingBack && (
        <ConfirmDialog
          title={t('settings.company.closedUntil.save')}
          message={t('settings.company.closedUntil.backAsk', { date: formatDate(draft, format) })}
          confirmLabel={t('journal.confirm.yes')}
          cancelLabel={t('journal.confirm.no')}
          onConfirm={() => {
            setMovingBack(false)
            void save(draft)
          }}
          onCancel={() => setMovingBack(false)}
        />
      )}
    </section>
  )
}
