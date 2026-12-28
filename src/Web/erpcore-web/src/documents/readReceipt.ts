import { ForbiddenError } from '../auth/apiFetch'
import { getJson, withQuery, type Payment } from '../journal/api'
import { getInvoice } from '../sales/api'
import { getReceivable } from '../sales/payments'
import { readOpeningDebts } from '../tills/api'
import { isNotPositive } from './money'

/** The payment a receipt is for; of a retail sale paid as it was posted only the invoice is known. */
export type ReceiptOf = { payment: Payment; customer?: string | null } | { invoiceId: string }

/** Money taken and still standing. Money given back, an undo and an undone payment have no receipt. */
export const hasReceipt = ({ kind = 'payment', amount, reversesId, reversedById }: Payment) =>
  (kind === 'payment' || kind === 'advance') && !reversesId && !reversedById && !isNotPositive(amount)

/** What a receipt says. */
export type Receipt = {
  payment: Payment
  customer: string | null
  /** The invoice, the old debt or the customer order the money is for. */
  target: { kind: 'invoice' | 'debt' | 'order'; number: string | null; date?: string; amount?: string }
  /** What is left to pay now; null for an order, and for someone who may not see it. */
  left: string | null
}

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
  if (payment.openingDebtId) {
    // A member limited to some warehouses takes this money but may not read the debts: the payment's own row says whose it is.
    const debts = await unlessForbidden(readOpeningDebts(signal, payment.customerId ?? undefined))
    if (!debts) {
      return {
        payment,
        customer: payment.customerName ?? null,
        target: { kind: 'debt', number: payment.oldNumber ?? null },
        left: null,
      }
    }
    const debt = debts.rows.find((row) => row.id === payment.openingDebtId)
    if (!debt) throw new Error('The old debt is not listed.')
    return {
      payment,
      customer: debt.customerName,
      target: { kind: 'debt', number: debt.number, date: debt.documentDate, amount: debt.amount },
      left: debt.remaining,
    }
  }
  if (!payment.invoiceId) {
    return {
      payment,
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
    payment,
    customer: invoice.buyerName ?? invoice.customerName ?? null,
    target: { kind: 'invoice', number: invoice.number, date: invoice.issueDate, amount: invoice.gross },
    left: receivable?.outstanding ?? null,
  }
}
