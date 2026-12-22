import { useCallback } from 'react'
import { useIntl } from 'react-intl'
import { SelectionDialog, type SelectionRow } from '../components/SelectionDialog'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatMoney } from '../i18n/format'
import { message } from '../i18n/locale'
import { listInvoices } from '../sales/api'

/**
 * The window "Create" of Qaytarmalar opens: the company's posted invoices, newest first, searched by number or customer. It only
 * chooses the invoice; the credit note form that follows sends what it sends from the invoice itself, and the server refuses
 * an invoice that cannot be returned.
 */
export function InvoicePicker({ onChoose, onClose }: { onChoose: (invoiceId: string) => void; onClose: () => void }) {
  const intl = useIntl()
  const format = useDisplayFormat()

  const search = useCallback(
    async (query: string): Promise<SelectionRow[]> => {
      const invoices = await listInvoices(null, undefined, { kind: 'invoice', status: 'posted', q: query.trim() || undefined })
      return invoices.map((invoice) => {
        const number = invoice.number ?? intl.formatMessage(message('sales.missing'))
        return {
          id: invoice.id,
          label: number,
          cells: [
            formatDate(invoice.issueDate, format),
            number,
            invoice.buyerName ?? (invoice.customerName || intl.formatMessage(message('sales.missing'))),
            formatMoney(invoice.gross, invoice.currency, format),
          ],
        }
      })
    },
    [intl, format],
  )

  return (
    <SelectionDialog
      title={intl.formatMessage(message('credit.pick.title'))}
      columns={[
        intl.formatMessage(message('journal.column.date')),
        intl.formatMessage(message('journal.column.number')),
        intl.formatMessage(message('journal.column.customer')),
        intl.formatMessage(message('journal.column.amount')),
      ]}
      search={search}
      initialQuery=""
      onChoose={(row) => onChoose(row.id)}
      onClose={onClose}
    />
  )
}
