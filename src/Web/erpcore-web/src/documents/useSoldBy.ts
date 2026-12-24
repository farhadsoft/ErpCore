import { useEffect, useState } from 'react'
import { getInvoice } from '../sales/api'

/** Who the corrected invoice names, for a credit note to show beside its own employee; null when it names nobody. */
export function useSoldBy(correctsInvoiceId: string | null): string | null {
  const [read, setRead] = useState<{ id: string; name: string | null } | null>(null)

  useEffect(() => {
    if (!correctsInvoiceId) return
    const abort = new AbortController()
    getInvoice(correctsInvoiceId, abort.signal).then(
      (invoice) => !abort.signal.aborted && setRead({ id: correctsInvoiceId, name: invoice.employeeName ?? null }),
      // The credit note stands without it.
      () => undefined,
    )
    return () => abort.abort()
  }, [correctsInvoiceId])

  return read && read.id === correctsInvoiceId ? read.name : null
}
