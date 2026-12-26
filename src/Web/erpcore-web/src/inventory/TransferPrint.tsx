import { createPortal } from 'react-dom'
import { useIntl } from 'react-intl'
import { ProductName } from '../catalog/ProductName'
import { unitName } from '../catalog/unitName'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatDateTime, formatTrimmedQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { SeriesText } from '../series/SeriesText'
import type { StockDocument } from './api'
import { documentMarks, expectedOf, isPositive, REASONS, sum } from './transit'
import { headingOf } from './TransferHistory'
import { MARK_LABELS } from './TransitMark'
import type { LineSeries, Products } from './TransferView'

type Line = StockDocument['lines'][number]

/** What differed on arrival; a line with one of these is written under the table. */
const DIFFERENCES = ['short', 'damaged_in', 'damaged_back', 'extra']

type Props = {
  document: StockDocument
  products: Products
  series: LineSeries
  title: string
  from: string
  to: string
  /** Empty when the company's name could not be read. */
  company: string
  printedAt: Date
}

/**
 * The transfer on paper (decision 55): the screen shows none of it, and print shows nothing else. While nothing is recorded it is
 * the sheet that travels with the goods, with a column to fill in and two signatures; after that it says where each quantity went.
 * No cost is printed, whoever prints it.
 */
export function TransferPrint({ document, products, series, title, from, to, company, printedAt }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  const missing = text('sales.missing')
  const receipts = document.receipts ?? []
  const rows = receipts.flatMap((receipt) => receipt.lines)
  const travelling = receipts.length === 0 && document.transitState === 'open'
  const figure = (value: string) => (isPositive(value) ? formatTrimmedQuantity(value, format) : '—')

  const total = (line: Line, outcomes: string[]) =>
    sum(rows.filter((row) => row.lineNo === line.lineNo && outcomes.includes(row.outcome)).map((row) => row.quantity))
  const column = (label: MessageKey, value: (line: Line) => string) => ({ label, value })
  const recorded = (label: MessageKey, outcomes: string[]) =>
    rows.some((row) => outcomes.includes(row.outcome)) ? [column(label, (line) => total(line, outcomes))] : []
  const stillOpen = (label: MessageKey, value: (line: Line) => string) =>
    document.transitState === 'open' && document.lines.some((line) => isPositive(value(line))) ? [column(label, value)] : []
  const columns = [
    column('transit.column.sent', (line) => line.quantity),
    ...(travelling
      ? []
      : [
          ...recorded('transit.column.received', ['good', 'damaged_in']),
          ...recorded('transit.column.returned', ['back_marked', 'back_unmarked']),
          ...recorded('transit.column.writtenOff', ['lost_open', 'lost_going_back']),
          ...stillOpen('transit.column.onTheWay', expectedOf),
          ...stillOpen('transit.mark.back', (line) => line.goingBack ?? '0'),
        ]),
  ]
  const differences = rows.filter((row) => DIFFERENCES.includes(row.outcome)).sort((a, b) => (a.lineNo ?? Infinity) - (b.lineNo ?? Infinity))
  // Goods that were not sent have no line number, so no series to name.
  const named = (productId: string, lineNo?: number | null) => {
    const product = products[productId]?.name || missing
    const name = lineNo == null ? undefined : series[lineNo]
    return name ? intl.formatMessage(message('series.ofProduct'), { product, series: name }) : product
  }
  const sent = [formatDate(document.documentDate, format), document.employeeName].filter(Boolean).join(' — ')
  const facts: [MessageKey, string][] = [
    ['posting.from', from],
    ['posting.to', to],
    ['transit.sent', sent],
  ]

  return createPortal(
    <div className="transfer-print">
      {company && <p className="transfer-print-company">{company}</p>}
      <h1>{title}</h1>
      <p className="transfer-print-state">
        {documentMarks(document)
          .map((mark) => text(MARK_LABELS[mark]))
          .join(' · ')}
      </p>
      <dl>
        {facts.map(([label, value]) => (
          <div key={label}>
            <dt>{text(label)}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
      {document.comment && <p>{document.comment}</p>}

      <table>
        <thead>
          <tr>
            <th>{text('form.line.no')}</th>
            <th>{text('form.line.product')}</th>
            <th>{text('form.line.unit')}</th>
            {columns.map(({ label }) => (
              <th key={label} className="amount">
                {text(label)}
              </th>
            ))}
            {travelling && <th className="amount">{text('transit.print.arrived')}</th>}
          </tr>
        </thead>
        <tbody>
          {document.lines.map((line) => {
            const unit = products[line.productId]?.unit
            return (
              <tr key={line.lineNo}>
                <td>{line.lineNo}</td>
                <td>
                  <ProductName product={products[line.productId]} />
                  {series[line.lineNo] && <SeriesText name={series[line.lineNo]} />}
                </td>
                <td>{unit ? unitName(intl, unit) : missing}</td>
                {columns.map(({ label, value }) => (
                  <td key={label} className="amount">
                    {figure(value(line))}
                  </td>
                ))}
                {travelling && <td className="amount" />}
              </tr>
            )
          })}
        </tbody>
      </table>

      {differences.map((row, index) => (
        <p key={index}>
          {`${row.lineNo ? `${row.lineNo}. ` : ''}${named(row.productId, row.lineNo)} — ${text(REASONS[row.reason ?? 'short'] ?? 'transit.reason.short')}`}
          {row.note ? `: ${row.note}` : ''}
        </p>
      ))}

      {travelling ? (
        <div className="transfer-print-signatures">
          <p>
            {text('transit.print.sentBy')}: <span />
          </p>
          <p>
            {text('transit.print.receivedBy')}: <span />
          </p>
        </div>
      ) : (
        <section>
          <h2>{text('transit.history')}</h2>
          <p>
            {text('transit.sent')} — {sent}
          </p>
          {receipts.map((receipt) => (
            <p key={receipt.id}>
              {[text(headingOf(receipt)), formatDateTime(receipt.recordedAt, format), receipt.employeeName].filter(Boolean).join(' — ')}
              {receipt.note && <span className="transfer-print-note">{receipt.note}</span>}
            </p>
          ))}
        </section>
      )}

      <p className="transfer-print-stamp">{intl.formatMessage(message('transit.print.printedAt'), { at: formatDateTime(printedAt.toISOString(), format) })}</p>
    </div>,
    window.document.body,
  )
}
