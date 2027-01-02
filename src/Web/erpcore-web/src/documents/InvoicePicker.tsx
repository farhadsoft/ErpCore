import { useCallback } from 'react'
import { useIntl } from 'react-intl'
import { SelectionDialog, type SelectionRow } from '../components/SelectionDialog'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatMoney, formatTrimmedQuantity } from '../i18n/format'
import { message } from '../i18n/locale'
import { listInvoices, type InvoiceLine } from '../sales/api'
import { matchesSearch } from './foldSearch'

/** How many goods a row names before it counts the rest; the searched ones are named first. */
const NAMED = 2

/**
 * The window "Create" of Qaytarmalar opens: the company's posted invoices, newest first, searched by number, customer, goods or
 * total. It only chooses the invoice; the credit note form that follows sends what it sends from the invoice itself, and the server refuses
 * an invoice that cannot be returned.
 */
export function InvoicePicker({ onChoose, onClose }: { onChoose: (invoiceId: string) => void; onClose: () => void }) {
  const intl = useIntl()
  const format = useDisplayFormat()

  const search = useCallback(
    async (query: string): Promise<SelectionRow[]> => {
      const invoices = await listInvoices(null, undefined, { kind: 'invoice', status: 'posted', q: query.trim() || undefined })
      const missing = intl.formatMessage(message('sales.missing'))
      const goodsOf = (line: InvoiceLine) => {
        const product = line.productName ?? missing
        const name = line.characteristic
          ? intl.formatMessage(message('series.ofProduct'), { product, series: line.characteristic })
          : product
        return `${name} ×${formatTrimmedQuantity(line.quantity, format)}`
      }
      return invoices.map((invoice) => {
        const number = invoice.number ?? missing
        // What can come back; an invoice of services only is told apart by those.
        const lines = invoice.lines ?? []
        const goods = lines.filter((line) => line.productKind !== 'service')
        const sold = goods.length > 0 ? goods : lines
        // The goods that were searched for come first, else the reason the row is found may be among the counted ones.
        const searched = (line: InvoiceLine) => query.trim() !== '' && matchesSearch(line.productName ?? '', query.trim())
        const named = [...sold.filter(searched), ...sold.filter((line) => !searched(line))]
        const rest = named.length - NAMED
        return {
          id: invoice.id,
          label: number,
          cells: [
            formatDate(invoice.issueDate, format),
            number,
            invoice.buyerName ?? (invoice.customerName || missing),
            named.slice(0, NAMED).map(goodsOf).join(', '),
            formatMoney(invoice.gross, invoice.currency, format),
          ],
          note: rest > 0 ? { at: 3, text: intl.formatMessage(message('credit.pick.more'), { n: rest }) } : undefined,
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
        intl.formatMessage(message('credit.pick.goods')),
        intl.formatMessage(message('journal.column.amount')),
      ]}
      search={search}
      tableClass="invoice-pick"
      initialQuery=""
      onChoose={(row) => onChoose(row.id)}
      onClose={onClose}
    />
  )
}
