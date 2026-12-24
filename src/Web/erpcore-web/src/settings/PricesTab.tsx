import { useId } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { getPriceSettings, savePriceSettings, type PriceSettings } from '../catalog/priceSetting/api'
import { message, type MessageKey } from '../i18n/locale'
import { SettingsForm } from './SettingsForm'
import { useSettingsForm } from './useSettingsForm'

/** Whether a price may start before today (GH #775). Everyone who reads the catalog sees it; only an administrator changes it. */
export function PricesTab() {
  const intl = useIntl()
  const hint = useId()
  const t = (id: MessageKey) => intl.formatMessage(message(id))
  const mayChange = can(useAuth().user, 'catalog.settings.manage')
  const form = useSettingsForm<PriceSettings>({ load: getPriceSettings, persist: savePriceSettings })

  return (
    <SettingsForm form={form}>
      {(settings) => (
        <>
          <h3>{t('settings.prices.title')}</h3>
          <label className="journal-toggle">
            <input
              type="checkbox"
              aria-describedby={hint}
              checked={settings.allowPastDates}
              disabled={!mayChange}
              onChange={(event) => {
                const allowPastDates = event.target.checked
                form.edit((now) => ({ ...now, allowPastDates }))
              }}
            />
            {t('settings.prices.allowPastDates')}
          </label>
          <p id={hint} className="muted">
            {t('settings.prices.hint')}
          </p>
        </>
      )}
    </SettingsForm>
  )
}
