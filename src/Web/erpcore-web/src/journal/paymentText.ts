import type { MessageKey } from '../i18n/locale'
import type { Payment } from './api'

export const PAYMENT_METHODS: Record<Payment['method'], MessageKey> = {
  cash: 'journal.method.cash',
  card: 'journal.method.card',
  bank: 'journal.method.bank',
}

/** Money given back to the buyer, on an invoice or on an order. */
export const isGivenBack = (payment: Pick<Payment, 'kind'>) => payment.kind === 'refund' || payment.kind === 'advance_refund'

/** Money taken or money given back. A row that does not say is a payment. */
export const paymentEntry = (payment: Pick<Payment, 'kind'>): MessageKey =>
  isGivenBack(payment) ? 'journal.entry.refund' : payment.kind === 'advance' ? 'journal.entry.advance' : 'journal.entry.payment'
