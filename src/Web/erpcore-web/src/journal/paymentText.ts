import type { MessageKey } from '../i18n/locale'
import type { Payment } from './api'

export const PAYMENT_METHODS: Record<Payment['method'], MessageKey> = {
  cash: 'journal.method.cash',
  card: 'journal.method.card',
  bank: 'journal.method.bank',
}

/** Money taken or money given back. A row that does not say is a payment. */
export const paymentEntry = (payment: Pick<Payment, 'kind'>): MessageKey =>
  payment.kind === 'refund' ? 'journal.entry.refund' : 'journal.entry.payment'
