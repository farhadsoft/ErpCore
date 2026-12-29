import { useId, useState } from 'react'
import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { ProblemError } from '../metadata/api'
import { getSessionLifetime, saveSessionLifetime, type SessionLifetime } from './api'
import { SettingsForm } from './SettingsForm'
import { useSettingsForm } from './useSettingsForm'

/** The form holds the box as typed; the server decides what a valid number of hours is. */
type Draft = { hours: string }

/**
 * The company's absolute session lifetime in hours (GH #725, the screen of GH #6). The bounds are the server's, read with the
 * value: nothing here knows them. A refusal (400) names them and what was typed.
 */
export function SessionTab() {
  const intl = useIntl()
  const format = useDisplayFormat()
  const hint = useId()
  const t = (id: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(id), values)
  const [bounds, setBounds] = useState<Pick<SessionLifetime, 'minHours' | 'maxHours'> | null>(null)
  const read = (loaded: SessionLifetime): Draft => {
    setBounds({ minHours: loaded.minHours, maxHours: loaded.maxHours })
    return { hours: String(loaded.hours) }
  }
  const form = useSettingsForm<Draft>({
    load: async (signal) => read(await getSessionLifetime(signal)),
    persist: async (draft) => {
      // An empty or non-numeric box is sent as no number, which the server refuses.
      await saveSessionLifetime(/^\s*\d+\s*$/.test(draft.hours) ? Number(draft.hours) : Number.NaN)
      // Saved already: if reading it back fails, show what was sent rather than claim the save failed.
      return getSessionLifetime().then(read, () => draft)
    },
  })

  function refused(cause: unknown, sent: Draft): string | null {
    if (!bounds || !(cause instanceof ProblemError) || cause.code !== 'identity.session_lifetime_invalid') return null
    const reason = t('settings.session.invalid', {
      typed: sent.hours.trim(),
      min: formatQuantity(String(bounds.minHours), format),
      max: formatQuantity(String(bounds.maxHours), format),
    })
    return t('settings.saveError', { reason })
  }

  return (
    <SettingsForm form={form} refused={refused}>
      {(draft) => (
        <div className="settings-columns">
          <section>
            <h3>{t('settings.session.title')}</h3>
            <label>
              {t('settings.session.hours')}
              <input
                type="text"
                inputMode="numeric"
                required
                aria-describedby={hint}
                value={draft.hours}
                onChange={(event) => {
                  const hours = event.target.value
                  form.edit(() => ({ hours }))
                }}
              />
            </label>
            {bounds && (
              <p id={hint} className="muted settings-hint">
                {t('settings.session.hint', {
                  min: formatQuantity(String(bounds.minHours), format),
                  max: formatQuantity(String(bounds.maxHours), format),
                })}
              </p>
            )}
          </section>
        </div>
      )}
    </SettingsForm>
  )
}
