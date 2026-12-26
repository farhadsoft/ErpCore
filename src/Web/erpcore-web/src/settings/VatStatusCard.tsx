import { useId, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatDateTime } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { VatRate } from '../journal/api'
import { NotSubjectProducts } from './NotSubjectProducts'
import { FROM_THE_BEGINNING, type VatStatus, type VatStatusRecord } from './vatApi'
import { VatStatusDialog } from './VatStatusDialog'

/** The lines "On documents": what today's status does, as the server does it for a company of this currency. */
function onDocuments(payer: boolean, currency: string): MessageKey[] {
  const azn = currency === 'AZN'
  // The server asks for the tax ID of an Azerbaijani payer, and of every Polish and German company.
  const taxId = (azn && payer) || currency === 'PLN' || currency === 'EUR'
  const said: MessageKey[] = []
  if (payer) said.push('settings.vat.status.doc.payerLines')
  else said.push(azn ? 'settings.vat.status.doc.noVatAz' : 'settings.vat.status.doc.noVat')
  if (taxId) said.push('settings.vat.status.doc.taxIdRequired')
  if (!payer && azn) said.push('settings.vat.status.doc.noTaxId')
  said.push(payer ? 'settings.vat.status.doc.netPrices' : 'settings.vat.status.doc.fullPrice')
  return said
}

/** What the card shows, read by the tab. `history` is null for who may not read it. */
export type VatStatusData = {
  status: VatStatus
  history: VatStatusRecord[] | null
  emails: ReadonlyMap<string, string>
  currency: string
}

/** Settings > Tax: whether the company is a VAT payer today, and the one place that records a change (GH #89). */
export function VatStatusCard({
  data,
  rates,
  onRecorded,
  onUnknown,
}: {
  data: VatStatusData
  rates: VatRate[]
  onRecorded: () => void
  onUnknown: () => void
}) {
  const intl = useIntl()
  const t = (id: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(id), values)
  const format = useDisplayFormat()
  const { user } = useAuth()
  const heading = useId()
  const [changing, setChanging] = useState(false)

  const { status, history, emails, currency } = data
  const manages = can(user, 'identity.company.manage')
  const day = (iso: string) =>
    iso === FROM_THE_BEGINNING ? t('settings.vat.status.beginning') : formatDate(iso, format)
  const payerWord = (payer: boolean) => t(payer ? 'settings.vat.status.yes' : 'settings.vat.status.no')
  const next = status.nextChange
  // The rates are changed for a payer, or ahead of a day the company is recorded to become one.
  const becoming = !status.isVatPayer && next?.isVatPayer === true
  const listsProducts =
    can(user, 'catalog.write') &&
    can(user, 'catalog.vat.manage') &&
    ((status.isVatPayer && status.since !== null) || next?.isVatPayer === true)

  return (
    <section className="vat-status" aria-labelledby={heading}>
      <div className="vat-status-head">
        <h3 id={heading}>{t('settings.vat.status.title')}</h3>
        {manages && (
          <button type="button" className="journal-button" onClick={() => setChanging(true)}>
            {t('settings.vat.status.change')}
          </button>
        )}
      </div>
      <p className="vat-status-now">
        <span>{t('settings.vat.status.label')}</span>
        <strong className={status.isVatPayer ? 'vat-pill yes' : 'vat-pill'}>{payerWord(status.isVatPayer)}</strong>
        {status.since !== null && (
          <span className="muted">
            {status.since === FROM_THE_BEGINNING
              ? day(status.since)
              : t('settings.vat.status.since', { date: day(status.since) })}
          </span>
        )}
      </p>
      {status.since === null && next === null && <p className="muted">{t('settings.vat.status.nothing')}</p>}
      {next !== null && (
        <p>
          {t(next.isVatPayer ? 'settings.vat.status.nextPayer' : 'settings.vat.status.nextNotPayer', {
            date: day(next.effectiveFrom),
          })}
        </p>
      )}
      {!manages && <p className="state-banner">{t('settings.vat.status.adminOnly')}</p>}
      {listsProducts && (
        <NotSubjectProducts
          rates={rates}
          hint={becoming ? t('settings.vat.status.products.early', { date: day(next.effectiveFrom) }) : undefined}
        />
      )}
      <h4>{t('settings.vat.status.documents')}</h4>
      <ul>
        {onDocuments(status.isVatPayer, currency).map((id) => (
          <li key={id}>{t(id)}</li>
        ))}
      </ul>
      {history !== null && history.length > 0 && (
        <>
          <h4>{t('settings.vat.status.history')}</h4>
          <div className="records journal">
            <table className="journal-table vat-history" data-cards>
              <thead>
                <tr>
                  <th>{t('settings.vat.status.history.from')}</th>
                  <th>{t('settings.vat.status.history.payer')}</th>
                  <th>{t('settings.vat.status.history.by')}</th>
                  <th>{t('settings.vat.status.history.at')}</th>
                </tr>
              </thead>
              <tbody>
                {history.map((row) => (
                  <tr key={row.id} className={row.replaced ? 'inactive' : undefined}>
                    <td data-label={t('settings.vat.status.history.from')}>{day(row.effectiveFrom)}</td>
                    <td data-label={t('settings.vat.status.history.payer')}>
                      {payerWord(row.isVatPayer)}
                      {row.replaced && <span className="muted"> · {t('settings.vat.status.history.replaced')}</span>}
                    </td>
                    <td data-label={t('settings.vat.status.history.by')}>
                      {(row.recordedBy !== null && emails.get(row.recordedBy)) || t('sales.missing')}
                    </td>
                    <td data-label={t('settings.vat.status.history.at')}>{formatDateTime(row.recordedAt, format)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </>
      )}
      {changing && (
        <VatStatusDialog
          status={status}
          aznCompany={currency === 'AZN'}
          onClose={() => setChanging(false)}
          onRecorded={() => {
            setChanging(false)
            onRecorded()
          }}
          onUnknown={onUnknown}
        />
      )}
    </section>
  )
}
