import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { useDocuments } from '../components/documentWindows'
import { OrdersJournal } from '../journal/RegisterJournals'
import { orderName } from './documentName'

/**
 * Müştəri sifarişləri: the journal. Each order, and each invoice made from one, opens in a window of its own (decision 175),
 * so the list stays as it was left.
 */
export function SalesOrders({ userId }: { userId?: string }) {
  const intl = useIntl()
  const documents = useDocuments()
  const canWrite = can(useAuth().user, 'sales.write')

  return (
    <OrdersJournal
      userId={userId}
      onOpen={(order) => documents.open({ type: 'order', id: order.id })}
      onCreate={canWrite ? () => documents.open({ type: 'order', id: null }) : undefined}
      holdsBack={(order) =>
        documents.holdsBack('order', order.id, [orderName(intl, order.number), order.customerName].filter(Boolean).join(', '))
      }
    />
  )
}
