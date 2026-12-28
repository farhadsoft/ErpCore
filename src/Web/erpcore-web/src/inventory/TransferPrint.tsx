import { useIntl } from 'react-intl'
import { ProductName } from '../catalog/ProductName'
import { PrintedAt, PrintLines, PrintSheet, PrintSignatures, type PrintColumn } from '../documents/PrintSheet'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatDateTime, formatTrimmedQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { SeriesText } from '../series/SeriesText'
import type { CompanyHead } from '../settings/useCompanyHead'
import type { StockDocument } from './api'
import { documentMarks, expectedOf, isPositive, REASONS, sum } from './transit'
import { headingOf } from './TransferHistory'
import { MARK_LABELS } from './TransitMark'
import type { LineSeries, Products } from './TransferView'
import { useSheetLines } from './useSheetLines'

type Line = StockDocument['lines'][number]

/** What differed on arrival; a line with one of these is written under the table. */
const DIFFERENCES = ['short', 'damaged_in', 'damaged_back', 'extra']

type Props = {
  document: StockDocument
  products: Products
  series: LineSeries
  from: string
  to: string
  company: CompanyHead
  printedAt: Date
}

/**
 * The transfer on paper (decision 55, drawn in ERPCO-773). While nothing is recorded it is the sheet that travels with the goods,
 * with a column to fill in and two signatures; after that it says where each quantity went. One moved in one step has no arrival
 * to record, so no column for it, but its goods are handed over and signed for just the same.
 * No cost is printed, whoever prints it.
 */
export function TransferPrint({ document, products, series, from, to, company, printedAt }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { unitOf, counted } = useSheetLines(document, products)
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  const missing = text('sales.missing')
  const receipts = document.receipts ?? []
  const rows = receipts.flatMap((receipt) => receipt.lines)
  const oneStep = document.transitState === undefined
  const travelling = receipts.length === 0 && (oneStep || document.transitState === 'open')
  const awaited = travelling && !oneStep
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

  const amount = columns.length > 1 ? 20 : 25
  const headings: PrintColumn[] = [
    { label: text('form.line.no'), width: 9 },
    { label: text('form.line.product') },
    { label: text('form.line.unit'), width: 15 },
    ...columns.map(({ label }) => ({ label: text(label), width: amount, amount: true })),
    ...(awaited ? [{ label: text('transit.print.arrived'), width: 30, amount: true, byHand: true }] : []),
  ]
  const lines = document.lines.map((line) => [
    line.lineNo,
    <>
      <ProductName product={products[line.productId]} />
      {series[line.lineNo] && <SeriesText name={series[line.lineNo]} />}
    </>,
    unitOf(line),
    ...columns.map(({ value }) => figure(value(line))),
    ...(awaited ? [null] : []),
  ])
  const stamp = <PrintedAt at={printedAt} />

  return (
    <PrintSheet
      className="transfer-print"
      title={text('nav.document.kind.transfer')}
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
      {!oneStep && (
        <p className="print-state">
          {documentMarks(document)
            .map((mark) => text(MARK_LABELS[mark]))
            .join(' · ')}
        </p>
      )}
      {document.comment && <p className="print-comment">{document.comment}</p>}

      <PrintLines
        columns={headings}
        rows={lines}
        total={counted}
        end={
          travelling && (
            <>
              <PrintSignatures labels={['transit.print.sentBy', 'transit.print.receivedBy']} />
              {stamp}
            </>
          )
        }
      />

      {differences.map((row, index) => (
        <p key={index}>
          {`${row.lineNo ? `${row.lineNo}. ` : ''}${named(row.productId, row.lineNo)} — ${text(REASONS[row.reason ?? 'short'] ?? 'transit.reason.short')}`}
          {row.note ? `: ${row.note}` : ''}
        </p>
      ))}

      {!travelling && (
        <>
          <section>
            <h2>{text('transit.history')}</h2>
            <p>
              {text('transit.sent')} — {sent}
            </p>
            {receipts.map((receipt) => (
              <p key={receipt.id}>
                {[text(headingOf(receipt)), formatDateTime(receipt.recordedAt, format), receipt.employeeName].filter(Boolean).join(' — ')}
                {receipt.note && <span className="print-note">{receipt.note}</span>}
              </p>
            ))}
          </section>
          {stamp}
        </>
      )}
    </PrintSheet>
  )
}
