import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { message } from '../i18n/locale'
import type { OpenItem } from './StockPostingForm'

/** The order a transfer was sent for: its number, which opens it for a member who reads sales. */
export function OrderLink({ order, openItem }: { order: { id: string; number: string | null }; openItem?: OpenItem }) {
  const intl = useIntl()
  const mayRead = can(useAuth().user, 'sales.read')
  const number = order.number ?? intl.formatMessage(message('sales.missing'))
  return mayRead && openItem ? (
    <button type="button" className="link-button" onClick={() => openItem('sales', 'sales.orders', order.id)}>
      {number}
    </button>
  ) : (
    <span>{number}</span>
  )
}
