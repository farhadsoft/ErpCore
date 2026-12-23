import { useEffect, useId, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { message, type MessageKey } from '../i18n/locale'
import { getCalendar, saveTimeZone } from './api'

/** The server's closed list (`CompanyTime.Zones`). */
const ZONES = ['Asia/Baku', 'Europe/Kyiv', 'Europe/Warsaw', 'Europe/Berlin', 'UTC']

/** The zone that decides which date is "today" for the company (GH #53). Stored as soon as it is picked, like the logo. */
export function TimeZoneSetting() {
  const intl = useIntl()
  const heading = useId()
  const hint = useId()
  const t = (id: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(id), values)
  const { user } = useAuth()
  const [zone, setZone] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    const abort = new AbortController()
    getCalendar(abort.signal).then(
      (calendar) => !abort.signal.aborted && setZone(calendar.timeZone),
      () => {},
    )
    return () => abort.abort()
  }, [])

  async function pick(next: string) {
    const saved = zone
    setZone(next)
    setBusy(true)
    setError(null)
    try {
      await saveTimeZone(next)
    } catch (cause) {
      setZone(saved)
      const forbidden = cause instanceof Error && cause.name === 'ForbiddenError'
      setError(
        forbidden
          ? t('settings.forbidden')
          : t('settings.saveError', { reason: cause instanceof Error ? cause.message : String(cause) }),
      )
    } finally {
      setBusy(false)
    }
  }

  if (zone === null) return null

  return (
    <section className="settings-logo" aria-labelledby={heading}>
      <h3 id={heading}>{t('settings.company.timeZone')}</h3>
      {error && (
        <p role="alert" className="error">
          {error}
        </p>
      )}
      <select
        aria-labelledby={heading}
        aria-describedby={hint}
        value={zone}
        disabled={busy || !can(user, 'identity.company.manage')}
        onChange={(event) => void pick(event.target.value)}
      >
        {ZONES.map((id) => (
          <option key={id} value={id}>
            {id}
          </option>
        ))}
      </select>
      <p id={hint} className="muted settings-hint">
        {t('settings.company.timeZone.hint')}
      </p>
    </section>
  )
}
