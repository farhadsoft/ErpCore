import { useState } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { DocumentJournal } from '../journal/DocumentJournal'
import type { InvoiceSummary } from '../sales/api'
import { InvoiceForm } from './InvoiceForm'
import { InvoicePicker } from './InvoicePicker'
import { OrderForm } from './OrderForm'

type View =
  | { mode: 'list' }
  | { mode: 'form'; id: string | null; copyOf: string | null; startPanel?: 'creditNote' }
  | { mode: 'order'; id: string }

type Props = {
  kind: InvoiceSummary['kind']
  initialId?: string
  userId?: string
  /** Opens another screen of the app: the tax settings, from a document with no VAT. */
  openItem?: (sectionId: string, itemId: string, recordId?: string) => void
}

/** Satış sənədləri and Qaytarmalar: the journal, the document form a row (or + Yarat, or Kopyala) opens, the invoice picker of Qaytarmalar's + Yarat, and a row's source order. */
export function SalesDocuments({ kind, initialId, userId, openItem }: Props) {
  // `initialId` opens that document's form first (a search hit).
  const [view, setView] = useState<View>(initialId ? { mode: 'form', id: initialId, copyOf: null } : { mode: 'list' })

  // Qaytarmalar's Yarat: the invoice the return is for is chosen first.
  const [picking, setPicking] = useState(false)

  const { user } = useAuth()
  const mayCredit = can(user, 'sales.credit')
  const mayWrite = can(user, 'sales.write')

  const list = () => setView({ mode: 'list' })

  if (view.mode === 'form') {
    return <InvoiceForm id={view.id} copyOf={view.copyOf} startPanel={view.startPanel} onClose={list} onOpenOrder={(id) => setView({ mode: 'order', id })} onOpenVatSettings={openItem && (() => openItem('settings', 'settings.company', 'tax'))} />
  }
  if (view.mode === 'order') {
    return (
      <OrderForm
        key={view.id}
        id={view.id}
        onClose={list}
        onOpenInvoice={(id) => setView({ mode: 'form', id, copyOf: null })}
      />
    )
  }
  return (
    <>
      <DocumentJournal
        kind={kind}
        userId={userId}
        onOpenOrder={(id) => setView({ mode: 'order', id })}
        onOpen={(row) => setView({ mode: 'form', id: row.id, copyOf: null })}
        onCreate={
          kind === 'invoice'
            ? mayWrite
              ? () => setView({ mode: 'form', id: null, copyOf: null })
              : undefined
            : mayCredit
              ? () => setPicking(true)
              : undefined
        }
        onCopy={kind === 'invoice' && mayWrite ? (row) => setView({ mode: 'form', id: null, copyOf: row.id }) : undefined}
      />
      {picking && (
        <InvoicePicker
          onClose={() => setPicking(false)}
          onChoose={(invoiceId) => {
            setPicking(false)
            setView({ mode: 'form', id: invoiceId, copyOf: null, startPanel: 'creditNote' })
          }}
        />
      )}
    </>
  )
}
