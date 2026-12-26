import { useState } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { OrdersJournal } from '../journal/RegisterJournals'
import { InvoiceForm } from './InvoiceForm'
import { OrderForm } from './OrderForm'

type View = { mode: 'list' } | { mode: 'order'; id: string | null } | { mode: 'invoice'; id: string }

/** Müştəri sifarişləri: the journal, the order form, and the invoice an order was turned into. */
export function SalesOrders({ userId, openItem }: { userId?: string; openItem?: (sectionId: string, itemId: string, recordId?: string) => void }) {
  const [view, setView] = useState<View>({ mode: 'list' })
  const list = () => setView({ mode: 'list' })
  const canWrite = can(useAuth().user, 'sales.write')

  if (view.mode === 'invoice') return <InvoiceForm id={view.id} onClose={list} onOpenOrder={(id) => setView({ mode: 'order', id })} onOpenVatSettings={openItem && (() => openItem('settings', 'settings.company', 'tax'))} />
  if (view.mode === 'order') {
    return (
      <OrderForm
        key={view.id ?? 'new'}
        id={view.id}
        onClose={list}
        onOpenInvoice={(id) => setView({ mode: 'invoice', id })}
      />
    )
  }
  return (
    <OrdersJournal
      userId={userId}
      onOpen={(order) => setView({ mode: 'order', id: order.id })}
      onCreate={canWrite ? () => setView({ mode: 'order', id: null }) : undefined}
    />
  )
}
