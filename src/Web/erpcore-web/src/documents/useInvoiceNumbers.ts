import { useEffect, useState } from 'react'
import type { AdvanceApplication } from '../sales/advances'
import { getOrder, type OrderDetail, type OrderInvoice } from '../sales/orders'

/**
 * The numbers of the invoices the order's money was used on. The order on screen may have been read while such an invoice was
 * still a draft, so a number it lacks is asked for again; an invoice of a shop the member does not see stays without one.
 */
export function useInvoiceNumbers(order: OrderDetail | null, uses: AdvanceApplication[] | undefined): ReadonlyMap<string, string> {
  const [fresh, setFresh] = useState<OrderInvoice[]>([])
  const numbers = new Map<string, string>()
  for (const invoice of [...(order?.invoices ?? []), ...fresh]) {
    if (invoice.number) numbers.set(invoice.id, invoice.number)
  }
  const orderId = order?.id
  const missing = (uses ?? []).filter((use) => !numbers.has(use.invoiceId)).map((use) => use.invoiceId).join()

  useEffect(() => {
    if (!orderId || !missing) return
    const abort = new AbortController()
    getOrder(orderId, abort.signal).then(
      (read) => !abort.signal.aborted && setFresh(read.invoices ?? []),
      () => undefined,
    )
    return () => abort.abort()
  }, [orderId, missing])

  return numbers
}
