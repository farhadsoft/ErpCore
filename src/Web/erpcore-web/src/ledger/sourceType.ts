import type { IntlShape } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'

const KEYS: Record<string, MessageKey> = {
  'sales.invoice': 'ledger.source.invoice',
  'sales.credit_note': 'ledger.source.creditNote',
  'inventory.movement': 'ledger.source.stock',
  'inventory.opening': 'ledger.source.opening',
  'payments.payment': 'ledger.source.payment',
  'payments.refund': 'ledger.source.refund',
  'payments.payment_reversal': 'ledger.source.paymentUndo',
  'payments.refund_reversal': 'ledger.source.refundUndo',
  'payments.expense': 'ledger.source.expense',
  'payments.expense_reversal': 'ledger.source.expenseUndo',
  'payments.opening': 'ledger.source.openingMoney',
  'payments.opening_reversal': 'ledger.source.openingMoneyUndo',
}

/** What an entry or a refused posting came from. A reversal carries the original's type with `.reversal` added, once per link. */
export function sourceTypeName(intl: IntlShape, sourceType: string): string {
  const key = KEYS[sourceType.replace(/(\.reversal)+$/, '')]
  return key ? intl.formatMessage(message(key)) : sourceType
}
