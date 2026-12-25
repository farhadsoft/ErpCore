import type { MessageKey } from '../i18n/locale'
import type { OrderInvoice } from '../sales/orders'

/** The state of one of an order's invoices, as the order's list and the Sell window say it. */
export function invoiceState(invoice: OrderInvoice): MessageKey {
  if (invoice.markedForDeletion) return 'journal.marked'
  return invoice.status === 'posted' ? 'sales.status.posted' : 'sales.status.draft'
}
