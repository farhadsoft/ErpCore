import type { IntlShape } from 'react-intl'
import { message } from '../i18n/locale'
import { ProblemError } from '../metadata/api'
import { getOrder, type OrderDetail, type OrderInvoice } from '../sales/orders'
import { isPositive } from '../sales/orderSend'
import { documentName, orderName } from './documentName'

/** The refusals that say an order has documents without saying which. */
const BLOCKED = ['sales.order_has_documents', 'sales.order_invoiced']

const invoiceNames = (intl: IntlShape, invoices: OrderInvoice[]) =>
  invoices.map((invoice) => documentName(intl, 'invoice', invoice.number))

const transferNames = (intl: IntlShape, transfers: NonNullable<OrderDetail['transfers']>) => {
  const transfer = intl.formatMessage(message('order.send.document'))
  return transfers.map((sent) => (sent.number ? `${transfer} ${sent.number}` : transfer))
}

function named(intl: IntlShape, sentence: string, order: OrderDetail, documents: string[]): string {
  if (documents.length === 0) return sentence
  const list = intl.formatMessage(message('order.documents'), {
    order: orderName(intl, order.number),
    documents: documents.join(', '),
  })
  return `${sentence} ${list}`
}

/**
 * `sentence` with the order and the documents that hold it named after it (decision 174). The order is read again, as the documents
 * may be newer than the screen; one this member may not see is not in the answer and is not named. Any other failure, or a read
 * that fails, leaves the sentence as it is.
 */
export async function withOrderDocuments(intl: IntlShape, cause: unknown, orderId: string, sentence: string): Promise<string> {
  if (!(cause instanceof ProblemError) || !BLOCKED.includes(cause.code ?? '')) return sentence
  const order = await getOrder(orderId).catch(() => null)
  if (!order) return sentence
  const invoices = (order.invoices ?? []).filter((invoice) => !invoice.markedForDeletion)
  return named(intl, sentence, order, [...invoiceNames(intl, invoices), ...transferNames(intl, order.transfers ?? [])])
}

/**
 * Why a mark for deletion was refused as `sales.order_has_documents`. Only a draft invoice or goods on the way hold a mark, so
 * only those are named: `draftSentence` with the draft invoices, else that the goods are on the way, with the transfers. With
 * neither in sight the answer is `draftSentence` alone.
 */
export async function refusedMark(intl: IntlShape, orderId: string, draftSentence: string): Promise<string> {
  const order = await getOrder(orderId).catch(() => null)
  if (!order) return draftSentence
  const drafts = (order.invoices ?? []).filter((invoice) => invoice.status === 'draft' && !invoice.markedForDeletion)
  if (drafts.length > 0) return named(intl, draftSentence, order, invoiceNames(intl, drafts))
  if (!(order.toSend ?? []).some((row) => isPositive(row.inTransit))) return draftSentence
  // Only the transfers that still carry something hold the mark; a received one is not named.
  const onTheWay = (order.transfers ?? []).filter((transfer) => transfer.onTheWay !== false)
  return named(intl, intl.formatMessage(message('order.send.markInTransit')), order, transferNames(intl, onTheWay))
}
