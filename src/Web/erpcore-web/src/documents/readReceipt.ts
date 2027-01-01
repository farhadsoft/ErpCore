import { ForbiddenError } from '../auth/apiFetch'
import { getJson, withQuery, type Payment } from '../journal/api'
import { getInvoice, type InvoiceLine } from '../sales/api'
import { getReceivable } from '../sales/payments'
import { readOpeningDebts } from '../tills/api'
import { readPaymentTake, type PaidDocument } from '../tills/customerDebt'
import { isAbove, isNotPositive } from './money'

/** The payment a receipt is for; of a retail sale paid as it was posted only the invoice is known. */
export type ReceiptOf = { payment: Payment; customer?: string | null } | { invoiceId: string }

/** Money taken and still standing. Money given back, an undo and an undone payment have no receipt. */
export const hasReceipt = ({ kind = 'payment', amount, reversesId, reversedById }: Payment) =>
  (kind === 'payment' || kind === 'advance') && !reversesId && !reversedById && !isNotPositive(amount)

/** The one document the money is for. */
type Paid = {
  customer: string | null
  /** The invoice, the old debt or the customer order the money is for. */
  target: { kind: 'invoice' | 'debt' | 'order'; number: string | null; date?: string; amount?: string }
  /** What is left to pay on it now; null for an order, and for someone who may not see it. */
  left: string | null
  /** The goods of the invoice paid (ERPCO-1026); an old debt and an order have none to list. */
  lines?: InvoiceLine[]
}

/** What a receipt says. */
export type Receipt = {
  payment: Payment
  customer: string | null
  /** All the money of the paper: the payment's, or that of every payment of its take. */
  amount: string
  /** What the customer has left to pay in all; null when the paper does not say it. */
  owedInAll: string | null
} & (
  | (Pick<Paid, 'target' | 'left' | 'lines'> & { documents: null })
  /** One take that paid several documents. */
  | { documents: PaidDocument[]; target: null; left: null; lines?: undefined }
)

/** The money was given back or the payment undone since the receipt was offered. */
export class PaymentReversedError extends Error {}

/** The payment as it is now: it may have been undone in another window since its receipt was offered. */
async function readPayment(of: ReceiptOf, signal: AbortSignal): Promise<Payment> {
  const known = 'payment' in of ? of.payment : null
  const { invoiceId, openingDebtId } = 'payment' in of ? of.payment : { invoiceId: of.invoiceId, openingDebtId: null }
  // The list cannot be asked for one order's money.
  if (known && !invoiceId && !openingDebtId) return known
  const query = invoiceId ? { invoiceId } : { openingDebtId }
  const rows = await getJson<Payment[]>(withQuery('/api/payments/payments', query), signal)
  const now = known ? (rows.find((row) => row.id === known.id) ?? known) : rows.find(hasReceipt)
  if (!now || !hasReceipt(now)) throw new PaymentReversedError()
  return now
}

/** An answer this member may not have: a receipt goes without it. */
const unlessForbidden = <T>(answer: Promise<T>): Promise<T | null> =>
  answer.catch((cause: unknown) => {
    if (cause instanceof ForbiddenError) return null
    throw cause
  })

export async function readReceipt(of: ReceiptOf, signal: AbortSignal): Promise<Receipt> {
  const payment = await readPayment(of, signal)
  // Money ahead of an order is of no take.
  const take = payment.invoiceId || payment.openingDebtId ? await readPaymentTake(payment.id, signal) : null
  if (take && take.documents.length > 1) {
    const { customerName: customer, amount, stillOwed: owedInAll, documents } = take
    return { payment, customer, amount, owedInAll, documents, target: null, left: null }
  }
  const paid = await readPaid(of, payment, signal)
  // Said of one document only when the customer owes more than what is left on it.
  const owed = take?.stillOwed ?? null
  const owedInAll = owed !== null && isAbove(owed, paid.left ?? '0') ? owed : null
  return { ...paid, payment, amount: payment.amount, owedInAll, documents: null }
}

async function readPaid(of: ReceiptOf, payment: Payment, signal: AbortSignal): Promise<Paid> {
  if (payment.openingDebtId) {
    // A member limited to some warehouses takes this money but may not read the debts: the payment's own row says whose it is.
    const debts = await unlessForbidden(readOpeningDebts(signal, payment.customerId ?? undefined))
    if (!debts) {
      return {
        customer: payment.customerName ?? null,
        target: { kind: 'debt', number: payment.oldNumber ?? null },
        left: null,
      }
    }
    const debt = debts.rows.find((row) => row.id === payment.openingDebtId)
    if (!debt) throw new Error('The old debt is not listed.')
    return {
      customer: debt.customerName,
      target: { kind: 'debt', number: debt.number, date: debt.documentDate, amount: debt.amount },
      left: debt.remaining,
    }
  }
  if (!payment.invoiceId) {
    return {
      customer: ('payment' in of && of.customer) || null,
      target: { kind: 'order', number: payment.orderNumber ?? null },
      left: null,
    }
  }
  const [invoice, receivable] = await Promise.all([
    getInvoice(payment.invoiceId, signal),
    unlessForbidden(getReceivable(payment.invoiceId, signal)),
  ])
  return {
    customer: invoice.buyerName ?? invoice.customerName ?? null,
    target: { kind: 'invoice', number: invoice.number, date: invoice.issueDate, amount: invoice.gross },
    left: receivable?.outstanding ?? null,
    lines: invoice.lines,
  }
}
