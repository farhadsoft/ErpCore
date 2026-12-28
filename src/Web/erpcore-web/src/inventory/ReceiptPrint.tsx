import { useIntl } from 'react-intl'
import { ProductName } from '../catalog/ProductName'
import { PrintedAt, PrintLines, PrintSheet, PrintSignatures, type PrintColumn } from '../documents/PrintSheet'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatAmount, formatDate, formatMoney, formatTrimmedQuantity, formatUnitCost } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { totalsByCurrency } from '../journal/decimal'
import { SeriesText } from '../series/SeriesText'
import type { CompanyHead } from '../settings/useCompanyHead'
import type { StockDocument } from './api'
import type { LineSeries, Products } from './TransferView'
import { useSheetLines } from './useSheetLines'

type Props = {
  document: StockDocument
  products: Products
  series: LineSeries
  warehouse: string
  company: CompanyHead
  printedAt: Date
}

/**
 * The goods receipt on paper (drawn in ERPCO-773), signed by who brought the goods and who took them in. The server sends costs
 * only to a person who may see them; without them the sheet has no price, no amount and no total. A cancelled one says so and
 * has nothing to sign.
 */
export function ReceiptPrint({ document, products, series, warehouse, company, printedAt }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { unitOf, counted } = useSheetLines(document, products)
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  const missing = text('sales.missing')
  const totals = totalsByCurrency(document.lines.flatMap((line) => (line.totalCost ? [line.totalCost] : [])))
  const costs = totals.length > 0
  const inCurrency = (key: MessageKey) => `${text(key)}\n(${totals.map(({ currency }) => currency).join(', ')})`
  const facts: [MessageKey, string][] = [
    ...(document.supplierName ? ([['form.field.supplier', document.supplierName]] as [MessageKey, string][]) : []),
    ['form.field.warehouse', warehouse],
  ]

  const columns: PrintColumn[] = [
    { label: text('form.line.no'), width: 9 },
    { label: text('form.line.product') },
    { label: text('posting.quantity'), width: 17, amount: true },
    { label: text('form.line.unit'), width: 15 },
    ...(costs
      ? [
          { label: inCurrency('form.line.price'), width: 24, amount: true },
          { label: inCurrency('reports.column.amount'), width: 30, amount: true },
        ]
      : []),
  ]
  const rows = document.lines.map((line) => [
    line.lineNo,
    <>
      <ProductName product={products[line.productId]} />
      {series[line.lineNo] && <SeriesText name={series[line.lineNo]} />}
    </>,
    formatTrimmedQuantity(line.quantity, format),
    unitOf(line),
    ...(costs
      ? [
          line.unitCost != null ? formatUnitCost(line.unitCost, format) : missing,
          line.totalCost ? formatAmount(line.totalCost.amount, format) : missing,
        ]
      : []),
  ])
  const sum = totals.map(({ currency, total }) => (total === null ? missing : formatMoney(total, currency, format))).join(' · ')

  return (
    <PrintSheet
      className="receipt-print"
      title={text('nav.document.kind.receipt')}
      number={document.number}
      date={formatDate(document.documentDate, format)}
      company={company}
    >
      <dl>
        {facts.map(([label, value]) => (
          <div key={label}>
            <dt>{text(label)}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
      {document.cancelledAt && <p className="print-state">{text('journal.status.cancelled')}</p>}

      <PrintLines
        columns={columns}
        rows={rows}
        total={
          <span className="print-sums">
            <span>{counted}</span>
            {costs && (
              <strong>
                {text('reports.total')}: {sum}
              </strong>
            )}
          </span>
        }
        end={
          <>
            {!document.cancelledAt && (
              <PrintSignatures labels={['print.goodsReceipt.handedOver', 'print.goodsReceipt.takenIn']} />
            )}
            <PrintedAt at={printedAt} />
          </>
        }
      />
    </PrintSheet>
  )
}
