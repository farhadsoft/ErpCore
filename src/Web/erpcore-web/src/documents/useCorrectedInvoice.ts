import { useEffect, useState } from 'react'
import { getInvoice, type InvoiceDetail } from '../sales/api'

/** The invoice a credit note corrects: who did its work and its number; null until it is read. */
export function useCorrectedInvoice(correctsInvoiceId: string | null): InvoiceDetail | null {
  const [read, setRead] = useState<InvoiceDetail | null>(null)

  useEffect(() => {
    if (!correctsInvoiceId) return
    const abort = new AbortController()
    getInvoice(correctsInvoiceId, abort.signal).then(
      (invoice) => !abort.signal.aborted && setRead(invoice),
      // The credit note stands without it.
      () => undefined,
    )
    return () => abort.abort()
  }, [correctsInvoiceId])

  return read && read.id === correctsInvoiceId ? read : null
}
