import { useState } from 'react'
import { DocumentJournal } from '../journal/DocumentJournal'
import type { InvoiceSummary } from '../sales/api'
import { InvoiceForm } from './InvoiceForm'
import { OrderForm } from './OrderForm'

type View = { mode: 'list' } | { mode: 'form'; id: string | null; copyOf: string | null } | { mode: 'order'; id: string }

type Props = { kind: InvoiceSummary['kind']; initialId?: string; userId?: string }

/** Satış sənədləri and Qaytarmalar: the journal, the document form a row (or + Yarat, or Kopyala) opens, and a row's source order. */
export function SalesDocuments({ kind, initialId, userId }: Props) {
  // `initialId` opens that document's form first (a search hit).
  const [view, setView] = useState<View>(initialId ? { mode: 'form', id: initialId, copyOf: null } : { mode: 'list' })

  const list = () => setView({ mode: 'list' })

  if (view.mode === 'form') {
    return <InvoiceForm id={view.id} copyOf={view.copyOf} onClose={list} onOpenOrder={(id) => setView({ mode: 'order', id })} />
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
    <DocumentJournal
      kind={kind}
      userId={userId}
      onOpenOrder={(id) => setView({ mode: 'order', id })}
      onOpen={(row) => setView({ mode: 'form', id: row.id, copyOf: null })}
      onCreate={kind === 'invoice' ? () => setView({ mode: 'form', id: null, copyOf: null }) : undefined}
      onCopy={kind === 'invoice' ? (row) => setView({ mode: 'form', id: null, copyOf: row.id }) : undefined}
    />
  )
}
