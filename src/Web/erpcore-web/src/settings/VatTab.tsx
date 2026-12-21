import { useId } from 'react'
import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatPercent } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { VAT_CATEGORY_LABELS, type VatRate } from '../journal/api'
import { listVatRates, setVatRate } from './api'
import { SettingsForm } from './SettingsForm'
import { useSettingsForm } from './useSettingsForm'

/**
 * One request per changed rate, in the one order the server's rules accept (`VatRateSettingsService`): first offer what is newly
 * offered, then move the default, and only then switch rates off, so the old default is no longer the default when it goes.
 */
async function saveRates(draft: VatRate[], saved: VatRate[]): Promise<VatRate[]> {
  const before = new Map(saved.map((rate) => [rate.code, rate]))
  const newDefault = draft.find((rate) => rate.isDefault && !before.get(rate.code)?.isDefault)

  for (const rate of draft) {
    if (rate.isEnabled && !before.get(rate.code)?.isEnabled && rate !== newDefault) await setVatRate(rate.code, true, false)
  }

  if (newDefault) await setVatRate(newDefault.code, true, true)

  for (const rate of draft) {
    if (!rate.isEnabled && before.get(rate.code)?.isEnabled) await setVatRate(rate.code, false, false)
  }

  // Every change is saved by now, so a failed read is not a failed save.
  return listVatRates().catch(() => draft)
}

export function VatTab() {
  const intl = useIntl()
  const defaultName = useId()
  const t = (id: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(id), values)
  const format = useDisplayFormat()
  const form = useSettingsForm<VatRate[]>({ load: listVatRates, persist: saveRates, reloadAfterFailure: true })

  return (
    <SettingsForm form={form}>
      {(rates) => (
        <>
          <p className="muted">{t('settings.vat.hint')}</p>
          <div className="records journal">
            <table className="journal-table vat-table">
              <thead>
                <tr>
                  <th>{t('journal.column.offered')}</th>
                  <th className="amount">{t('journal.column.percent')}</th>
                  <th>{t('journal.column.name')}</th>
                  <th>{t('journal.column.category')}</th>
                  <th>{t('journal.default')}</th>
                </tr>
              </thead>
              <tbody>
                {rates.map((rate) => {
                  const name = rate.label || rate.code
                  return (
                    <tr key={rate.code} className={rate.isDefault ? 'selected' : rate.isEnabled ? undefined : 'inactive'}>
                      <td>
                        <input
                          type="checkbox"
                          aria-label={t('settings.vat.offered', { name })}
                          checked={rate.isEnabled}
                          // The default is always offered: move the default first.
                          disabled={rate.isDefault}
                          onChange={(event) => {
                            const isEnabled = event.target.checked
                            form.edit((now) =>
                              now.map((other) => (other.code === rate.code ? { ...other, isEnabled } : other)),
                            )
                          }}
                        />
                      </td>
                      <td className="amount">{formatPercent(String(rate.percent), format)}</td>
                      <td>{name}</td>
                      <td>{t(VAT_CATEGORY_LABELS[rate.category])}</td>
                      <td>
                        <input
                          type="radio"
                          name={defaultName}
                          aria-label={t('settings.vat.default', { name })}
                          checked={rate.isDefault}
                          onChange={() =>
                            form.edit((now) =>
                              now.map((other) =>
                                other.code === rate.code
                                  ? { ...other, isEnabled: true, isDefault: true }
                                  : { ...other, isDefault: false },
                              ),
                            )
                          }
                        />
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        </>
      )}
    </SettingsForm>
  )
}
