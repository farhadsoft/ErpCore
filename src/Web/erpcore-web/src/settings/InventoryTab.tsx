import { useEffect, useId, useState } from 'react'
import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import { listOnTheWay, ON_THE_WAY_LIMIT } from '../inventory/transit'
import { ProblemError } from '../metadata/api'
import { getInventorySettings, saveInventorySettings, type InventorySettings } from './api'
import { SettingsForm } from './SettingsForm'
import { StockStates } from './StockStates'
import { useSettingsForm } from './useSettingsForm'

export function InventoryTab() {
  const intl = useIntl()
  // Every open window stays mounted, so an id must not repeat between two of them.
  const hint = useId()
  const seriesHint = useId()
  const receiptHint = useId()
  const t = (id: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(id), values)
  const form = useSettingsForm<InventorySettings>({ load: getInventorySettings, persist: saveInventorySettings })

  /** Why stock by series stays on. */
  function refused(cause: unknown): string | null {
    if (!(cause instanceof ProblemError)) return null
    if (cause.code === 'inventory.characteristics_in_stock') {
      return t('settings.inventory.series.inStock', { count: cause.blocked?.products ?? 0 })
    }
    if (cause.code === 'inventory.characteristics_on_orders') {
      return t('settings.inventory.series.onOrders', { orders: cause.blocked?.orders?.join(', ') ?? '' })
    }
    return null
  }

  return (
    <>
      <SettingsForm form={form} refused={refused}>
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
            {settings.useCharacteristics !== undefined && (
              <>
                <h3>{t('settings.inventory.series.title')}</h3>
                <label className="journal-toggle">
                  <input
                    type="checkbox"
                    aria-describedby={seriesHint}
                    checked={settings.useCharacteristics}
                    onChange={(event) => {
                      const useCharacteristics = event.target.checked
                      form.edit((now) => ({ ...now, useCharacteristics }))
                    }}
                  />
                  {t('settings.inventory.series')}
                </label>
                <p id={seriesHint} className="muted">
                  {t('settings.inventory.series.hint')}
                </p>
              </>
            )}
            <h3>{t('settings.inventory.transfers')}</h3>
            <label className="journal-toggle">
              <input
                type="checkbox"
                aria-describedby={receiptHint}
                checked={settings.requireTransferReceipt}
                onChange={(event) => {
                  const requireTransferReceipt = event.target.checked
                  form.edit((now) => ({ ...now, requireTransferReceipt }))
                }}
              />
              {t('settings.inventory.requireReceipt')}
            </label>
            <p id={receiptHint} className="muted">
              {t('settings.inventory.requireReceipt.hint')}
            </p>
            <OpenTransfersNote />
          </>
        )}
      </SettingsForm>
      {/* Beside the form, not in it: a state is saved by its own dialog. It waits for the settings, which only a manager may read. */}
      {form.draft !== undefined && <StockStates />}
    </>
  )
}

/**
 * Says how many transfers are on the way, which turning the switch off does not close. It reads them only once the settings
 * are on screen, and a failed read says nothing.
 */
function OpenTransfersNote() {
  const intl = useIntl()
  const [count, setCount] = useState(0)
  useEffect(() => {
    const abort = new AbortController()
    listOnTheWay('', abort.signal).then(
      (rows) => !abort.signal.aborted && setCount(rows.length),
      () => !abort.signal.aborted && setCount(0),
    )
    return () => abort.abort()
  }, [])
  if (count === 0) return null
  return (
    <div className="count-warn">
      <p>
        {intl.formatMessage(message('settings.inventory.requireReceipt.open'), {
          n: count >= ON_THE_WAY_LIMIT ? `${count}+` : `${count}`,
        })}
      </p>
    </div>
  )
}
