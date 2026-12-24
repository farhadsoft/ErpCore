import { useId } from 'react'
import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import { getInventorySettings, saveInventorySettings, type InventorySettings } from './api'
import { SettingsForm } from './SettingsForm'
import { StockStates } from './StockStates'
import { useSettingsForm } from './useSettingsForm'

export function InventoryTab() {
  const intl = useIntl()
  // Every open window stays mounted, so an id must not repeat between two of them.
  const hint = useId()
  const t = (id: MessageKey) => intl.formatMessage(message(id))
  const form = useSettingsForm<InventorySettings>({ load: getInventorySettings, persist: saveInventorySettings })

  return (
    <>
      <SettingsForm form={form}>
        {(settings) => (
          <>
            <h3>{t('settings.inventory.title')}</h3>
            <label className="journal-toggle">
              <input
                type="checkbox"
                aria-describedby={hint}
                checked={settings.allowNegativeStock}
                onChange={(event) => {
                  const allowNegativeStock = event.target.checked
                  form.edit((now) => ({ ...now, allowNegativeStock }))
                }}
              />
              {t('settings.inventory.allowNegativeStock')}
            </label>
            <p id={hint} className="muted">
              {t('settings.inventory.hint')}
            </p>
          </>
        )}
      </SettingsForm>
      {/* Beside the form, not in it: a state is saved by its own dialog. It waits for the settings, which only a manager may read. */}
      {form.draft !== undefined && <StockStates />}
    </>
  )
}
