import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import { ProblemError } from '../metadata/api'
import { getLegalDetails, saveLegalDetails, type LegalDetails } from './api'
import { SettingsForm } from './SettingsForm'
import { useSettingsForm } from './useSettingsForm'

/**
 * The server's limits (`CompanyProfileService`). An IBAN is at most 34 characters once its spaces are dropped; a printed one has
 * up to 8 of them.
 */
const FIELDS = [
  { field: 'iban', label: 'settings.legal.iban', max: 42 },
  { field: 'secondTaxId', label: 'settings.legal.secondTaxId', max: 20 },
  { field: 'legalForm', label: 'settings.legal.legalForm', max: 50 },
] as const satisfies ReadonlyArray<{ field: keyof LegalDetails; label: MessageKey; max: number }>

/** The legal details. The IBAN is checked by the server only, which answers why it refused. */
export function LegalTab() {
  const intl = useIntl()
  const t = (id: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(id), values)
  const form = useSettingsForm<LegalDetails>({
    load: getLegalDetails,
    persist: async (draft) => {
      await saveLegalDetails(draft)
      // Read back: the server rewrites the IBAN. Saved already, so a failed read is not a failed save.
      return getLegalDetails().catch(() => draft)
    },
  })

  /** The boxes hold the length limits, so the IBAN is what the server can still refuse. */
  function refused(cause: unknown, sent: LegalDetails): string | null {
    const typed = sent.iban.trim()
    if (!(cause instanceof ProblemError) || cause.code !== 'identity.company_invalid' || typed === '') return null
    return t('settings.saveError', { reason: t('settings.legal.ibanInvalid', { typed }) })
  }

  return (
    <SettingsForm form={form} refused={refused}>
      {(draft) => {
        const input = (name: (typeof FIELDS)[number]['field']) => {
          const { field, label, max } = FIELDS.find((candidate) => candidate.field === name)!
          return (
            <label>
              {t(label)}
              <input
                type="text"
                autoComplete="off"
                spellCheck={false}
                maxLength={max}
                value={draft[field]}
                onChange={(event) => {
                  const value = event.target.value
                  form.edit((now) => ({ ...now, [field]: value }))
                }}
              />
            </label>
          )
        }

        return (
          <div className="settings-columns">
            <section>
              <h3>{t('settings.legal.entity')}</h3>
              {input('legalForm')}
              {input('secondTaxId')}
            </section>
            <section>
              <h3>{t('settings.legal.bank')}</h3>
              {input('iban')}
              <label className="journal-toggle">
                <input
                  type="checkbox"
                  checked={draft.issueEQaime}
                  onChange={(event) => {
                    const issueEQaime = event.target.checked
                    form.edit((now) => ({ ...now, issueEQaime }))
                  }}
                />
                {t('settings.legal.issueEQaime')}
              </label>
            </section>
          </div>
        )
      }}
    </SettingsForm>
  )
}
