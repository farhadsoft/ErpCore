import { useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { useDocuments } from '../components/documentWindows'
import { DocumentJournal } from '../journal/DocumentJournal'
import type { InvoiceSummary } from '../sales/api'
import { documentName } from './documentName'
import { InvoicePicker } from './InvoicePicker'

type Props = {
  kind: InvoiceSummary['kind']
  userId?: string
}

/**
 * Satış sənədləri and Qaytarmalar: the journal and the invoice picker of Qaytarmalar's + Yarat. Each document opens in a window
 * of its own (decision 175), so the list stays as it was left.
 */
export function SalesDocuments({ kind, userId }: Props) {
  const intl = useIntl()
  const documents = useDocuments()
  // Qaytarmalar's Yarat: the invoice the return is for is chosen first.
  const [picking, setPicking] = useState(false)

  const { user } = useAuth()
  const mayCredit = can(user, 'sales.credit')
  const mayWrite = can(user, 'sales.write')

  return (
    <>
      <DocumentJournal
        kind={kind}
        userId={userId}
        onOpenOrder={(id) => documents.open({ type: 'order', id })}
        onOpen={(row) => documents.open({ type: row.kind, id: row.id })}
        holdsBack={(row) =>
          documents.holdsBack(
            row.kind,
            row.id,
            [documentName(intl, row.kind, row.number), row.buyerName || row.customerName].filter(Boolean).join(', '),
          )
        }
        onCreate={
          kind === 'invoice'
            ? mayWrite
              ? () => documents.open({ type: 'invoice', id: null })
              : undefined
            : mayCredit
              ? () => setPicking(true)
              : undefined
        }
        onCopy={kind === 'invoice' && mayWrite ? (row) => documents.open({ type: 'invoice', id: null, copyOf: row.id }) : undefined}
      />
      {picking && (
        <InvoicePicker
          onClose={() => setPicking(false)}
          onChoose={(invoiceId) => {
            setPicking(false)
            documents.open({ type: 'credit_note', id: null, returnOf: invoiceId })
          }}
        />
      )}
    </>
  )
}
