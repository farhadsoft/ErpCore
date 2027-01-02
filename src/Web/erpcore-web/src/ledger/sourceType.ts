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
  'payments.advance': 'ledger.source.advance',
  'payments.advance_refund': 'ledger.source.advanceRefund',
  'payments.advance_reversal': 'ledger.source.advanceUndo',
  'payments.advance_application': 'ledger.source.advanceUsed',
  'payments.advance_unapply': 'ledger.source.advanceTakenBack',
  'payments.expense': 'ledger.source.expense',
  'payments.expense_reversal': 'ledger.source.expenseUndo',
  'payments.transfer': 'ledger.source.moneyTransfer',
  'payments.transfer_reversal': 'ledger.source.moneyTransferUndo',
  'payments.owner_money': 'ledger.source.ownerMoney',
  'payments.owner_money_reversal': 'ledger.source.ownerMoneyUndo',
  'payments.supplier_payment': 'ledger.source.supplierPayment',
  'payments.supplier_payment_reversal': 'ledger.source.supplierPaymentUndo',
  'payments.opening_payable': 'ledger.source.openingPayable',
  'payments.opening_payable_reversal': 'ledger.source.openingPayableUndo',
  'payments.opening': 'ledger.source.openingMoney',
  'payments.opening_reversal': 'ledger.source.openingMoneyUndo',
  'payments.opening_receivable': 'ledger.source.openingDebt',
  'payments.opening_receivable_reversal': 'ledger.source.openingDebtUndo',
  'payments.opening_advance': 'ledger.source.openingAdvance',
  'payments.opening_advance_reversal': 'ledger.source.openingAdvanceUndo',
}

/** What an entry or a refused posting came from. A reversal carries the original's type with `.reversal` added, once per link. */
export function sourceTypeName(intl: IntlShape, sourceType: string): string {
  const key = KEYS[sourceType.replace(/(\.reversal)+$/, '')]
  return key ? intl.formatMessage(message(key)) : sourceType
}
