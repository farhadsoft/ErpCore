import { useIntl } from 'react-intl'
import { orderName } from '../documents/documentName'
import { message } from '../i18n/locale'
import { useRecordNames } from '../metadata/useRecordNames'
import type { DebtOfMoney, OrderOfMoney } from './api'
import { useInvoiceRefs, type InvoiceRef } from './useInvoiceRefs'

type MoneyRow = OrderOfMoney & DebtOfMoney & { invoiceId: string | null }

/**
 * The document and the customer of each money row: those of its invoice, of its customer order, or of the old debt it pays or the
 * old advance it gives back. An order's customer is read from the catalog, so someone who may not read customers gets none; a row of
 * an old document carries the name.
 */
export function useMoneyDocuments(rows: readonly MoneyRow[]): (row: MoneyRow) => InvoiceRef {
  const intl = useIntl()
  const invoices = useInvoiceRefs(rows.map((row) => row.invoiceId ?? ''))
  const customers = useRecordNames('customer', rows.map((row) => (row.invoiceId || row.openingDebtId || row.openingAdvanceId ? '' : (row.customerId ?? ''))))
  return (row) => {
    if (row.openingDebtId || row.openingAdvanceId) {
      return {
        number: intl.formatMessage(message(row.openingDebtId ? 'journal.oldDebt' : 'journal.oldAdvance'), { number: row.oldNumber ?? '' }),
        customer: row.customerName ?? null,
      }
    }
    return row.invoiceId
      ? (invoices[row.invoiceId] ?? { number: null, customer: null })
      : {
          number: row.orderNumber ? orderName(intl, row.orderNumber) : null,
          customer: customers[row.customerId ?? ''] || null,
        }
  }
}
