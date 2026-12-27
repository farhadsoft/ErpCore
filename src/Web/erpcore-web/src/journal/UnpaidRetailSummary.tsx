import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { useDocuments } from '../components/documentWindows'
import { LoadError } from '../components/states'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney } from '../i18n/format'
import { message } from '../i18n/locale'
import type { UnpaidRetail } from './api'
import type { UnpaidRetailState } from './useUnpaidRetail'

/** The line above a report or the day total: how many retail sales owe, how much, and each by its number (ERPCO-725). */
export function UnpaidRetailSummary({ state, anyDate }: { state: UnpaidRetailState; anyDate?: boolean }) {
  const intl = useIntl()

  if (!state.unpaid) {
    return <LoadError text={intl.formatMessage(message('retail.unpaid.unchecked'))} cause={state.cause} onRetry={state.retry} />
  }
  return <Owed unpaid={state.unpaid} anyDate={anyDate} />
}

function Owed({ unpaid, anyDate }: { unpaid: UnpaidRetail; anyDate?: boolean }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const documents = useDocuments()
  const opens = can(useAuth().user, 'sales.read')

  return (
    <div className="state-banner unpaid-retail">
      <span className="unpaid-retail-text">
        <strong>
          {intl.formatMessage(message('retail.unpaid.summary'), {
            count: unpaid.invoices.length,
            amount: formatMoney(unpaid.total, unpaid.currency, format),
          })}
        </strong>
        {anyDate && <span>{intl.formatMessage(message('retail.unpaid.anyDate'))}</span>}
      </span>
      <span className="unpaid-retail-links">
        {unpaid.invoices.map((invoice) =>
          opens ? (
            <button
              key={invoice.invoiceId}
              type="button"
              className="link-button"
              onClick={() => documents.open({ type: 'invoice', id: invoice.invoiceId })}
            >
              {invoice.number}
            </button>
          ) : (
            <span key={invoice.invoiceId}>{invoice.number}</span>
          ),
        )}
      </span>
    </div>
  )
}
