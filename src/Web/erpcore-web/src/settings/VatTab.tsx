import { useEffect, useId, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatPercent } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { VAT_CATEGORY_LABELS, type VatRate } from '../journal/api'
import { listMembers } from '../members/api'
import { getCompany, listVatRates, setVatRate } from './api'
import { SettingsForm } from './SettingsForm'
import { useSettingsForm } from './useSettingsForm'
import { getVatStatus, listVatStatuses } from './vatApi'
import { VatStatusCard, type VatStatusData } from './VatStatusCard'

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

/**
 * The status card's data. The history and who recorded it are for who manages the company. The currency and the names only
 * word the card, so it is shown without them when they cannot be read.
 */
async function loadStatus(manages: boolean, signal: AbortSignal): Promise<VatStatusData> {
  const [status, history, members, company] = await Promise.all([
    getVatStatus(signal),
    manages ? listVatStatuses(signal) : null,
    manages ? listMembers(signal).catch(() => []) : [],
    getCompany(signal).catch(() => null),
  ])
  return {
    status,
    history,
    emails: new Map(members.map((member) => [member.userId, member.email])),
    currency: company?.baseCurrency ?? '',
  }
}

export function VatTab() {
  const intl = useIntl()
  const defaultName = useId()
  const t = (id: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(id), values)
  const reasonOf = useReason()
  const format = useDisplayFormat()
  const form = useSettingsForm<VatRate[]>({ load: listVatRates, persist: saveRates, reloadAfterFailure: true })
  const manages = can(useAuth().user, 'identity.company.manage')
  const [data, setData] = useState<VatStatusData | null>(null)
  const [failure, setFailure] = useState<{ cause: unknown } | null>(null)
  const [tick, setTick] = useState(0)

  useEffect(() => {
    const abort = new AbortController()
    loadStatus(manages, abort.signal).then(
      (loaded) => {
        if (abort.signal.aborted) return
        setFailure(null)
        setData(loaded)
      },
      (cause: unknown) => {
        if (!abort.signal.aborted) setFailure({ cause })
      },
    )
    return () => abort.abort()
  }, [manages, tick])

  // A status decides the default rate, so both are read again; rates the user is editing are left as they are.
  const reread = () => {
    setTick((now) => now + 1)
    if (!form.dirty) form.retry()
  }
  const payer = data?.status.isVatPayer
  // Only a country with a "not subject" rate has its default held there; the server leaves the others' settings alone.
  const locked = payer === false && (form.draft?.some((rate) => rate.category === 'NotSubject') ?? false)

  const table = (
    <SettingsForm form={form}>
      {(rates) => (
        <>
          <p className="muted">{t('settings.vat.hint')}</p>
          {locked && <p>{t('settings.vat.status.locked')}</p>}
          {payer === true && !rates.some((rate) => rate.isDefault) && (
            <p className="state-banner">{t('settings.vat.status.noDefault')}</p>
          )}
          <div className="records journal">
            <table className="journal-table vat-table" data-cards>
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
                      <td data-card="cell" data-label={t('journal.column.offered')}>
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
                      <td className="amount" data-card="cell" data-label={t('journal.column.percent')}>
                        {formatPercent(String(rate.percent), format)}
                      </td>
                      <td data-card="cell" data-label={t('journal.column.name')}>
                        {name}
                      </td>
                      <td data-card="cell" data-label={t('journal.column.category')}>
                        {t(VAT_CATEGORY_LABELS[rate.category])}
                      </td>
                      <td data-card="cell" data-label={t('journal.default')}>
                        <input
                          type="radio"
                          name={defaultName}
                          aria-label={t('settings.vat.default', { name })}
                          checked={locked ? rate.category === 'NotSubject' : rate.isDefault}
                          // Not a payer: the server holds the default at "not subject".
                          disabled={locked}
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

  return (
    <>
      {data !== null ? (
        <VatStatusCard data={data} rates={form.draft ?? []} onRecorded={reread} onUnknown={reread} />
      ) : failure === null ? (
        <p role="status" className="muted">
          {t('settings.loading')}
        </p>
      ) : (
        <>
          <p role="alert" className="error">
            {t('settings.loadError', { reason: reasonOf(failure.cause) })}
          </p>
          <button type="button" className="journal-button" onClick={() => setTick((now) => now + 1)}>
            {t('journal.retry')}
          </button>
        </>
      )}
      <h3>{t('nav.item.vatRates')}</h3>
      {table}
    </>
  )
}
