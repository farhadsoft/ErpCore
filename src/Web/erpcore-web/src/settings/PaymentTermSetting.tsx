import { useId, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { savePaymentTerm } from './api'

/** The server's limit (`Tenant.MaxDefaultPaymentTermDays`). */
const MAX_DAYS = 365

/**
 * The days from the issue date to the due date of an invoice that names none (GH #74); an empty box is the 14 days of a company
 * that set nothing. A text box, not a number box: that one reads as empty while it holds something that is not a number, and empty
 * is a value here. Stored by its own button.
 */
export function PaymentTermSetting({ saved, onSaved }: { saved: number | null; onSaved: (days: number | null) => void }) {
  const intl = useIntl()
  const heading = useId()
  const hint = useId()
  const problem = useId()
  const t = (id: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(id), values)
  const { user } = useAuth()
  const reasonOf = useReason()
  const stored = saved === null ? '' : String(saved)
  const [typed, setTyped] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [justSaved, setJustSaved] = useState(false)
  const text = typed ?? stored
  const manages = can(user, 'identity.company.manage')

  async function save() {
    setJustSaved(false)
    const wanted = text.trim()
    if (wanted !== '' && (!/^\d+$/.test(wanted) || Number(wanted) > MAX_DAYS)) {
      setError(t('settings.saveError', { reason: t('settings.company.paymentTerm.invalid', { typed: wanted }) }))
      return
    }

    const days = wanted === '' ? null : Number(wanted)
    setBusy(true)
    setError(null)
    try {
      await savePaymentTerm(days)
      onSaved(days)
      setTyped(null)
      setJustSaved(true)
    } catch (cause) {
      const forbidden = cause instanceof Error && cause.name === 'ForbiddenError'
      setError(forbidden ? t('settings.forbidden') : t('settings.saveError', { reason: reasonOf(cause) }))
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="settings-logo" aria-labelledby={heading}>
      <h3 id={heading}>{t('settings.company.paymentTerm')}</h3>
      {error && (
        <p id={problem} role="alert" className="error">
          {error}
        </p>
      )}
      <div className="settings-row">
        <input
          type="text"
          inputMode="numeric"
          maxLength={10}
          aria-labelledby={heading}
          aria-describedby={error ? `${problem} ${hint}` : hint}
          aria-invalid={error ? true : undefined}
          value={text}
          disabled={busy || !manages}
          onChange={(event) => {
            setJustSaved(false)
            setTyped(event.target.value)
          }}
        />
        <button type="button" className="journal-button" disabled={busy || !manages || text.trim() === stored} onClick={() => void save()}>
          {t('settings.company.paymentTerm.save')}
        </button>
        <span role="status">
          {justSaved ? t('settings.saved') : ''}
        </span>
      </div>
      <p id={hint} className="muted settings-hint">
        {t('settings.company.paymentTerm.hint')}
      </p>
    </section>
  )
}
