import { useEffect, useState, type ReactNode } from 'react'
import { flushSync } from 'react-dom'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited, type SessionUser } from '../auth/session'
import { ProductName } from '../catalog/ProductName'
import { Banner, LockedNotice } from '../components/states'
import { FormButton } from '../documents/DocumentChrome'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { totalsByCurrency } from '../journal/decimal'
import { useRecordSummaries } from '../metadata/useRecordNames'
import { quantityText } from '../reporting/quantityText'
import { SeriesText } from '../series/SeriesText'
import { useSeriesNames } from '../series/useSeriesNames'
import { getCompany } from '../settings/api'
import { ActionKeys } from '../sales/actionKeys'
import type { StockDocument } from './api'
import { OrderLink } from './OrderLink'
import type { OpenItem } from './StockPostingForm'
import { documentMarks, expectedOf, isPositive, REASONS, sum } from './transit'
import { quantitiesOf, type Outcome, type Received } from './transferAction'
import { TransferConfirmReturn } from './TransferConfirmReturn'
import { TransferHistory } from './TransferHistory'
import { TransferPrint } from './TransferPrint'
import { TransferReturnQuestion, TransferWriteOffQuestion } from './TransferQuestions'
import { TransitMarks } from './TransitMark'
import { TransferReceive } from './TransferReceive'
import { useWarehouses } from './useWarehouses'

const hasExpected = (document: StockDocument) => document.lines.some((line) => isPositive(expectedOf(line)))

/** Whether this member records what arrives here, and whether the receive form is what they came for. */
function receiving(user: SessionUser | null, document: StockDocument) {
  const own = (id: string | null) => !isLimited(user) || (id !== null && (user?.warehouseIds?.includes(id) ?? false))
  const allowed =
    document.transitState === 'open' && hasExpected(document) && can(user, 'inventory.transfer.receive') && own(document.targetWarehouseId)
  // A member of the receiving side only gets the form at once. Who could also be the sender presses a button first.
  return { allowed, atOnce: allowed && isLimited(user) && !own(document.warehouseId) }
}

/** What the sending side may do about goods on the way: each only at its own warehouse, as the server asks. */
function sending(user: SessionUser | null, document: StockDocument) {
  const own = !isLimited(user) || (document.warehouseId !== null && (user?.warehouseIds?.includes(document.warehouseId) ?? false))
  const open = document.transitState === 'open' && own
  return {
    confirm: open && document.lines.some((line) => isPositive(line.goingBack ?? '0')) && can(user, 'inventory.transfer.receive'),
    takeBack: open && hasExpected(document) && can(user, 'inventory.write'),
    writeOff: open && can(user, 'inventory.transfer.writeoff'),
  }
}

type Props = {
  document: StockDocument
  onChange: (document: StockDocument) => void
  close: ReactNode
  openItem?: OpenItem
}

/** A transfer whose goods are sent and then received (decision 55): where it stands, and receiving it. */
export function TransferView({ document, onChange, close, openItem }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { user } = useAuth()
  const warehouses = useWarehouses()
  const products = useRecordSummaries(
    'product',
    [...document.lines.map((line) => line.productId), ...(document.receipts ?? []).flatMap((receipt) => receipt.lines.map((line) => line.productId))],
  )
  const names = useSeriesNames(document.lines.flatMap((line) => (line.characteristicId ? [line.productId] : [])))
  // By line number: two lines of one product are told apart by their series.
  const series: LineSeries = Object.fromEntries(
    document.lines.flatMap((line) => {
      const name = names.get(line.characteristicId ?? '')
      return name ? [[line.lineNo, name]] : []
    }),
  )
  // The form the person opened, or the question they were asked.
  const [pressed, setPressed] = useState<'receive' | 'confirm' | null>(null)
  const [question, setQuestion] = useState<'return' | 'writeOff' | null>(null)
  const [keys] = useState(() => new ActionKeys())
  const [done, setDone] = useState<Received | null>(null)
  // Someone else acted first: the form stays, with the new quantities.
  const [stale, setStale] = useState<Received | null>(null)
  // The printed sheet is headed with the company's name; one that cannot be read leaves the sheet without it.
  const [company, setCompany] = useState('')
  useEffect(() => {
    const abort = new AbortController()
    getCompany(abort.signal).then(
      (answer) => setCompany(answer.company.name),
      () => {},
    )
    return () => abort.abort()
  }, [])
  const [printedAt, setPrintedAt] = useState<Date | null>(null)
  // Left in the page after printing, the sheet would be what any later print gives, from a hidden window too.
  useEffect(() => {
    const clear = () => setPrintedAt(null)
    window.addEventListener('afterprint', clear)
    return () => window.removeEventListener('afterprint', clear)
  }, [])
  const print = () => {
    // The sheet must be in the page before the browser draws it.
    flushSync(() => setPrintedAt(new Date()))
    window.print()
  }
  const text = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const missing = text('sales.missing')
  const warehouseName = (id: string | null) => warehouses.find((warehouse) => warehouse.id === id)?.name ?? missing
  const from = warehouseName(document.warehouseId)
  const to = warehouseName(document.targetWarehouseId)
  const { allowed, atOnce } = receiving(user, document)
  const expected = hasExpected(document)
  const { confirm, takeBack, writeOff } = sending(user, document)
  const form = confirm && pressed === 'confirm' ? 'confirm' : allowed && (pressed === 'receive' || (atOnce && done === null)) ? 'receive' : null
  const start = () => {
    setDone(null)
    setStale(null)
  }
  const outcome: Outcome = {
    onDone: (next, said) => {
      setStale(null)
      setPressed(null)
      setQuestion(null)
      setDone(said)
      onChange(next)
    },
    onStale: (next, said) => {
      setStale(said)
      setQuestion(null)
      onChange(next)
    },
  }
  const title = document.number ? `${text('nav.item.transfer')} ${document.number}` : text('nav.item.transfer')
  const facts: [MessageKey, string][] = [
    ['posting.from', from],
    ['posting.to', to],
    ['transit.sent', [formatDate(document.documentDate, format), document.employeeName].filter(Boolean).join(' · ')],
  ]

  return (
    <>
      <div className="document-heading">
        <div className="document-title">
          <h2>{title}</h2>
        </div>
        <TransitMarks marks={documentMarks(document)} />
      </div>

      {(done ?? stale) && (
        <p role="status" className="transfer-done">
          {(done ?? stale)?.said(from, to)}
        </p>
      )}
      {/* With nothing more expected, what is open is on its way back. */}
      {document.transitState === 'open' && !atOnce && !form && (
        <Banner>{text(expected ? 'transit.senderNotice' : 'transit.backNotice', { to })}</Banner>
      )}

      <dl className="transfer-facts">
        {facts.map(([label, value]) => (
          <div key={label}>
            <dt>{text(label)}</dt>
            <dd>{value}</dd>
          </div>
        ))}
        {document.salesOrder && (
          <div>
            <dt>{text('journal.column.order')}</dt>
            <dd>
              <OrderLink order={document.salesOrder} openItem={openItem} />
            </dd>
          </div>
        )}
      </dl>
      {document.comment && <p className="transfer-comment">{document.comment}</p>}

      {form === 'receive' && (
        <TransferReceive
          // New quantities are a new form: what was typed for the old ones does not fit them.
          key={quantitiesOf(document)}
          document={document}
          products={products}
          series={series}
          keys={keys}
          outcome={outcome}
          title={title}
          close={close}
        />
      )}
      {form === 'confirm' && (
        <TransferConfirmReturn
          key={quantitiesOf(document)}
          document={document}
          products={products}
          series={series}
          keys={keys}
          outcome={outcome}
          from={from}
          title={title}
          close={close}
        />
      )}
      {form === null && (
        <>
          <div className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
            {confirm && (
              <FormButton
                primary
                text={text('transit.confirmReturn')}
                onClick={() => {
                  start()
                  setPressed('confirm')
                }}
              />
            )}
            {allowed && (
              <FormButton
                primary={!confirm}
                text={text('transit.receive')}
                onClick={() => {
                  start()
                  setPressed('receive')
                }}
              />
            )}
            {takeBack && (
              <FormButton
                text={text('transit.return')}
                onClick={() => {
                  start()
                  setQuestion('return')
                }}
              />
            )}
            {writeOff && (
              <FormButton
                text={text('transit.writeOff')}
                onClick={() => {
                  start()
                  setQuestion('writeOff')
                }}
              />
            )}
            <FormButton text={text('reports.print')} onClick={print} />
            <span className="journal-toolbar-end">{close}</span>
          </div>
          {printedAt && (
            <TransferPrint
              document={document}
              products={products}
              series={series}
              title={title}
              from={from}
              to={to}
              company={company}
              printedAt={printedAt}
            />
          )}
          {document.transitState === 'closed' && <LockedNotice>{text('stockDoc.locked')}</LockedNotice>}
          <SentLines document={document} products={products} series={series} />
        </>
      )}
      {takeBack && question === 'return' && (
        <TransferReturnQuestion
          document={document}
          products={products}
          series={series}
          keys={keys}
          outcome={outcome}
          from={from}
          onCancel={() => setQuestion(null)}
        />
      )}
      {writeOff && question === 'writeOff' && (
        <TransferWriteOffQuestion
          document={document}
          products={products}
          series={series}
          keys={keys}
          outcome={outcome}
          from={from}
          onCancel={() => setQuestion(null)}
        />
      )}

      <TransferHistory document={document} products={products} series={series} />
    </>
  )
}

export type Products = ReturnType<typeof useRecordSummaries>

/** The series name of each line that has one, by line number. */
export type LineSeries = Readonly<Record<number, string>>

/** The sent lines and how far each is: received, going back, still on the way. */
function SentLines({ document, products, series }: { document: StockDocument; products: Products; series: LineSeries }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  const missing = text('sales.missing')
  const rows = (document.receipts ?? []).flatMap((receipt) => receipt.lines)
  const total = (lineNo: number, outcomes: string[]) =>
    sum(rows.filter((row) => row.lineNo === lineNo && outcomes.includes(row.outcome)).map((row) => row.quantity))
  const has = (outcomes: string[]) => rows.some((row) => outcomes.includes(row.outcome))
  const columns: { label: MessageKey; value: (line: StockDocument['lines'][number]) => string }[] = [
    { label: 'transit.column.sent', value: (line) => line.quantity },
    ...(has(['good', 'damaged_in'])
      ? [{ label: 'transit.column.received' as const, value: (line: StockDocument['lines'][number]) => total(line.lineNo, ['good', 'damaged_in']) }]
      : []),
    ...(has(['back_marked', 'back_unmarked'])
      ? [{ label: 'transit.column.returned' as const, value: (line: StockDocument['lines'][number]) => total(line.lineNo, ['back_marked', 'back_unmarked']) }]
      : []),
    ...(has(['lost_open', 'lost_going_back'])
      ? [{ label: 'transit.column.writtenOff' as const, value: (line: StockDocument['lines'][number]) => total(line.lineNo, ['lost_open', 'lost_going_back']) }]
      : []),
    // Before anything is recorded, what is on the way is what was sent.
    ...(document.transitState === 'open' && rows.length > 0
      ? [{ label: 'transit.column.onTheWay' as const, value: (line: StockDocument['lines'][number]) => line.open ?? '0' }]
      : []),
  ]
  const totals = document.lines.flatMap((line) => (line.totalCost ? [line.totalCost] : []))
  const quantity = (value: string, productId: string) =>
    isPositive(value) ? quantityText(intl, format, value, products[productId]?.unit ?? null) : missing

  return (
    <>
      <table className="document-lines" data-cards>
        <thead>
          <tr>
            <th>{text('form.line.no')}</th>
            <th>{text('form.line.product')}</th>
            {columns.map((column) => (
              <th key={column.label} className="amount">
                {text(column.label)}
              </th>
            ))}
            {totals.length > 0 && <th className="amount">{text('journal.column.totalCost')}</th>}
          </tr>
        </thead>
        <tbody>
          {document.lines.map((line) => {
            // What was said about the line when something differed.
            const problems = rows.filter(
              (row) => row.lineNo === line.lineNo && ['short', 'damaged_in', 'damaged_back', 'extra'].includes(row.outcome),
            )
            return (
              <tr key={line.lineNo} data-differs={problems.length > 0 || undefined}>
                <td data-card="index">{line.lineNo}</td>
                <td data-card="title" data-label={text('form.line.product')}>
                  <ProductName product={products[line.productId]} />
                  {series[line.lineNo] && <SeriesText name={series[line.lineNo]} />}
                  {problems.map((row, index) => (
                    <small className="field-note transfer-note" key={index}>
                      <b>{text(REASONS[row.reason ?? 'short'] ?? 'transit.reason.short')}</b>
                      {row.note ? ` · ${row.note}` : ''}
                    </small>
                  ))}
                  {isPositive(line.goingBack ?? '0') && (
                    <small className="field-note transfer-back">
                      {intl.formatMessage(message('transit.goingBack'), { q: quantity(line.goingBack ?? '0', line.productId) })}
                    </small>
                  )}
                </td>
                {columns.map((column) => (
                  <td key={column.label} className="amount" data-label={text(column.label)}>
                    {quantity(column.value(line), line.productId)}
                  </td>
                ))}
                {totals.length > 0 && (
                  <td className="amount" data-label={text('journal.column.totalCost')}>
                    {line.totalCost ? <MoneyText amount={line.totalCost.amount} currency={line.totalCost.currency} /> : missing}
                  </td>
                )}
              </tr>
            )
          })}
        </tbody>
      </table>
      {totals.length > 0 && (
        <div className="document-foot">
          <dl className="document-totals">
            <dt>{text('journal.column.totalCost')}</dt>
            <dd>
              {totalsByCurrency(totals).map(({ currency, total: amount }) =>
                amount === null ? (
                  <span key={currency}>{missing}</span>
                ) : (
                  <span key={currency} className="journal-total">
                    <MoneyText amount={amount} currency={currency} />
                  </span>
                ),
              )}
            </dd>
          </dl>
        </div>
      )}
    </>
  )
}
