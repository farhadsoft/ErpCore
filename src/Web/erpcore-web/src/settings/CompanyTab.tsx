import { useId, useState } from 'react'
import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import { ClosedUntilSetting } from './ClosedUntilSetting'
import { PaymentTermSetting } from './PaymentTermSetting'
import { getCompany, saveCompany, uploadLogo, type Company } from './api'
import { SettingsForm } from './SettingsForm'
import { TimeZoneSetting } from './TimeZoneSetting'
import { useSettingsForm } from './useSettingsForm'

/** The server's limits (`CompanyProfileService`). */
const FIELDS: Record<keyof Company, { label: MessageKey; max: number }> = {
  name: { label: 'settings.company.name', max: 200 },
  taxId: { label: 'settings.company.taxId', max: 20 },
  addressLine1: { label: 'settings.company.addressLine1', max: 200 },
  addressLine2: { label: 'settings.company.addressLine2', max: 200 },
  city: { label: 'settings.company.city', max: 100 },
  postalCode: { label: 'settings.company.postalCode', max: 20 },
  email: { label: 'settings.company.email', max: 254 },
  phone: { label: 'settings.company.phone', max: 40 },
}

/**
 * Documents print an address only when it has both its first line and its city (`TenantProfileQuery`), so once any address box is
 * filled, those two are required. The server answers the stored boxes as they are, so a half address saved through the API shows
 * here and is completed or cleared.
 */
const ADDRESS_FIELDS = ['addressLine1', 'addressLine2', 'city', 'postalCode'] as const

function required(field: keyof Company, draft: Company): boolean {
  if (field === 'name') return true
  if (field !== 'addressLine1' && field !== 'city') return false
  return ADDRESS_FIELDS.some((other) => draft[other].trim() !== '')
}

export function CompanyTab({ onOpen }: { onOpen: (sectionId: string, itemId: string, recordId?: string) => void }) {
  const intl = useIntl()
  const t = (id: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(id), values)
  const [hasLogo, setHasLogo] = useState(false)
  const [baseCurrency, setBaseCurrency] = useState('')
  const [paymentTerm, setPaymentTerm] = useState<number | null>(null)
  const currencyHint = useId()
  const form = useSettingsForm<Company>({
    load: async (signal) => {
      const loaded = await getCompany(signal)
      setHasLogo(loaded.hasLogo)
      setBaseCurrency(loaded.baseCurrency)
      setPaymentTerm(loaded.paymentTermDays)
      return loaded.company
    },
    persist: async (draft) => {
      await saveCompany(draft)
      // Saved already: if reading it back fails, show what was sent rather than claim the save failed.
      return getCompany().then(
        (loaded) => loaded.company,
        () => draft,
      )
    },
  })

  /**
   * The boxes hold the length limits, so what the server can still refuse is a name of spaces only, a name with a hidden character
   * (a pasted tab) or the email address.
   */
  function refused(cause: unknown, sent: Company): string | null {
    if (!(cause instanceof ProblemError) || cause.code !== 'identity.company_invalid') return null
    const email = sent.email.trim()
    if (sent.name.trim() === '') return t('settings.saveError', { reason: t('settings.company.nameMissing') })
    if (/\p{Cc}/u.test(sent.name.trim())) return t('settings.saveError', { reason: t('settings.company.nameControlChars') })
    return email === '' ? null : t('settings.saveError', { reason: t('settings.company.emailInvalid', { typed: email }) })
  }

  return (
    <>
      <SettingsForm form={form} refused={refused}>
        {(draft) => {
          const input = (field: keyof Company) => (
            <label key={field}>
              {t(FIELDS[field].label)}
              <input
                type="text"
                inputMode={field === 'email' ? 'email' : field === 'phone' ? 'tel' : undefined}
                required={required(field, draft)}
                maxLength={FIELDS[field].max}
                value={draft[field]}
                onChange={(event) => {
                  const value = event.target.value
                  form.edit((now) => ({ ...now, [field]: value }))
                }}
              />
            </label>
          )

          return (
            <div className="settings-columns">
              <section>
                <h3>{t('settings.company.section')}</h3>
                {(['name', 'taxId'] as const).map(input)}
                <label>
                  {t('settings.company.baseCurrency')}
                  <input type="text" readOnly aria-describedby={currencyHint} value={baseCurrency} />
                </label>
                <p id={currencyHint} className="muted settings-hint">
                  {t('settings.company.baseCurrency.hint')}
                </p>
              </section>
              <section>
                <h3>{t('settings.company.contact')}</h3>
                {(['phone', 'email', ...ADDRESS_FIELDS] as const).map(input)}
                <p className="muted settings-hint">{t('settings.company.addressHint')}</p>
              </section>
            </div>
          )
        }}
      </SettingsForm>
      {form.draft !== undefined && <Logo hasLogo={hasLogo} onSaved={() => setHasLogo(true)} />}
      {form.draft !== undefined && <PaymentTermSetting saved={paymentTerm} onSaved={setPaymentTerm} />}
      {form.draft !== undefined && <TimeZoneSetting />}
      {form.draft !== undefined && <ClosedUntilSetting onOpen={onOpen} />}
    </>
  )
}

/** The logo is stored as soon as it is picked: it is a file of its own, not part of the profile form. */
function Logo({ hasLogo, onSaved }: { hasLogo: boolean; onSaved: () => void }) {
  const intl = useIntl()
  const logoHeading = useId()
  const reasonOf = useReason()
  const t = (id: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(id), values)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function upload(file: File) {
    setBusy(true)
    setError(null)
    try {
      await uploadLogo(file)
      onSaved()
    } catch (cause) {
      // A 403 arrives as the server's short title; say what it means instead.
      const forbidden = cause instanceof Error && cause.name === 'ForbiddenError'
      setError(forbidden ? t('settings.forbidden') : t('settings.saveError', { reason: reasonOf(cause) }))
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="settings-logo" aria-labelledby={logoHeading}>
      <h3 id={logoHeading}>{t('settings.company.logo')}</h3>
      <p className="settings-logo-box">{t(hasLogo ? 'settings.company.logo.saved' : 'settings.company.logo.none')}</p>
      {error && (
        <p role="alert" className="error">
          {error}
        </p>
      )}
      {/* The browser words its own file button in its own language, so the label is the button and the input is only hidden. */}
      <label className="journal-button settings-file">
        {t('settings.company.logo.choose')}
        <input
          className="visually-hidden"
          type="file"
          accept="image/png,image/jpeg"
          disabled={busy}
          onChange={(event) => {
            const file = event.target.files?.[0]
            // Cleared, so picking the same file again after a failure tries again.
            event.target.value = ''
            if (file) void upload(file)
          }}
        />
      </label>
    </section>
  )
}
