import { useEffect, useEffectEvent, useId, useRef, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { ProductName } from '../catalog/ProductName'
import { productText } from '../catalog/productText'
import { useDocumentName, useDocumentWindow } from '../components/documentWindows'
import { Banner, LoadError, LockedNotice, Skeleton } from '../components/states'
import { useWindowState } from '../components/windowContext'
import { DocumentHeading, FormButton, useDocumentKeys } from '../documents/DocumentChrome'
import { PrintNotices } from '../documents/PrintNotices'
import { usePrintSheet } from '../documents/usePrintSheet'
import { EmployeeDialogs } from '../employees/EmployeePicker'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { totalsByCurrency } from '../journal/decimal'
import { WarnIcon, ZeroCostNote } from '../journal/ZeroCostNote'
import { quantityText } from '../reporting/quantityText'
import { SeriesText } from '../series/SeriesText'
import { getStockDocument, type DocumentKind, type StockDocument, type StockDocumentLine } from './api'
import { CancelledReceiptNotice, CancelReceiptButton } from './CancelReceipt'
import {
  CancelledNotice,
  CancelQuestion,
  CancelRefusal,
  OpeningMovements,
  OpeningToolbar,
  useOpeningCancel,
} from './OpeningDocument'
import type { OpenItem } from './StockPostingForm'
import { TransferPrint } from './TransferPrint'
import { TransferView } from './TransferView'
import { ReceiptPrint } from './ReceiptPrint'
import { OrderLink } from './OrderLink'
import { useInventoryFailure } from './useInventoryFailure'
import { useStockDocumentNames } from './useStockDocumentNames'
import { useWindowUnsaved } from '../unsaved'

const TITLES: Record<DocumentKind, MessageKey> = {
  receipt: 'nav.item.goodsReceipt',
  issue: 'nav.item.goodsIssue',
  transfer: 'nav.item.transfer',
  opening: 'nav.item.openingStock',
}

const isZero = (value: string) => !/[1-9]/.test(value)

/** A receipt's line is free when its unit cost is 0; an issue or a transfer when nothing was costed out. */
function costsNothing(kind: DocumentKind, line: StockDocumentLine): boolean {
  if (kind === 'receipt') return line.unitCost != null && isZero(line.unitCost)
  return line.totalCost != null && isZero(line.totalCost.amount)
}

type Props = {
  kind: DocumentKind
  id: string
  onClose: () => void
  /** A new document of the same kind, where the view offers it. */
  onCreate?: () => void
  openItem?: OpenItem
}

/** A posted stock document, read only. Opening stock and a goods receipt can also be cancelled from here. */
export function StockDocumentView({ kind, id, onClose, onCreate, openItem }: Props) {
  const intl = useIntl()
  const reason = useInventoryFailure()
  const [loaded, setLoaded] = useState<StockDocument | null>(null)
  const [failed, setFailed] = useState<{ reason: string; cause: unknown } | null>(null)
  const [attempt, setAttempt] = useState(0)
  const section = useRef<HTMLElement>(null)
  const format = useDisplayFormat()
  const documentWindow = useDocumentWindow()
  const unsaved = useWindowUnsaved()
  useDocumentName(id, {
    number: loaded?.number,
    party: loaded?.supplierName ?? undefined,
    date: loaded ? formatDate(loaded.documentDate, format) : undefined,
    posted: true,
  })

  useEffect(() => {
    const abort = new AbortController()
    getStockDocument(id, abort.signal).then(
      (document) => !abort.signal.aborted && setLoaded(document),
      (cause: unknown) => !abort.signal.aborted && setFailed({ reason: reason(cause).text, cause }),
    )
    return () => abort.abort()
    // The failure text reads the locale; a language change must not reload the document.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [id, attempt])

  // A window shown again may hold what has since changed: goods received, or cancelled from another place (decision 122).
  const { visit } = useWindowState()
  const readAt = useRef(visit)
  const apply = useEffectEvent((next: StockDocument) => {
    if (!unsaved() && JSON.stringify(next) !== JSON.stringify(loaded)) setLoaded(next)
  })
  const reread = useEffectEvent((signal: AbortSignal) => {
    if (!documentWindow || !loaded || unsaved()) return
    getStockDocument(id, signal).then(
      (next) => !signal.aborted && apply(next),
      () => undefined, // what is on screen stays, and the next action says what is wrong
    )
  })
  useEffect(() => {
    if (readAt.current === visit) return
    readAt.current = visit
    const abort = new AbortController()
    reread(abort.signal)
    return () => abort.abort()
  }, [visit])

  useDocumentKeys(section, { close: onClose })

  const close = <FormButton text={intl.formatMessage(message('form.close'))} shortcut="close" onClick={onClose} />

  return (
    <section className="records document" ref={section}>
      {loaded && kind === 'transfer' && loaded.transitState ? (
        <TransferView document={loaded} close={close} onChange={setLoaded} openItem={openItem} />
      ) : loaded ? (
        <Posted
          kind={kind}
          document={loaded}
          close={close}
          onChange={setLoaded}
          onCreate={onCreate}
          openItem={openItem}
        />
      ) : (
        <>
          {close}
          {failed ? (
            <LoadError
              text={intl.formatMessage(message('form.loadFailed'), { reason: failed.reason })}
              cause={failed.cause}
              onRetry={() => {
                setFailed(null)
                setAttempt((previous) => previous + 1)
              }}
            />
          ) : (
            <Skeleton />
          )}
        </>
      )}
    </section>
  )
}

function Posted({
  kind,
  document,
  close,
  onChange,
  onCreate,
  openItem,
}: {
  kind: DocumentKind
  document: StockDocument
  close: ReactNode
  onChange: (document: StockDocument) => void
  onCreate?: () => void
  openItem?: OpenItem
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const ids = useId()
  const opening = kind === 'opening'
  // A transfer moved in one step: its paper goes with the goods, so it is the sheet without costs (ERPCO-770).
  const transfer = kind === 'transfer'
  const onPaper = transfer || kind === 'receipt'
  const { products, series, warehouses, company, state, readAgain } = useStockDocumentNames(document, onPaper)
  const job = usePrintSheet({ enabled: onPaper, state, readAgain })
  const printedAt = job.state === 'ready' ? job.printedAt : null
  const cancelling = useOpeningCancel(document, onChange)
  const [movements, setMovements] = useState(false)
  const cancelled = !!document.cancelledAt
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  const missing = text('sales.missing')
  const warehouseName = (id: string | null) => warehouses.find((warehouse) => warehouse.id === id)?.name ?? missing

  const lineSeries = Object.fromEntries(
    document.lines.flatMap((line) => {
      const name = series.get(line.characteristicId ?? '')
      return name ? [[line.lineNo, name]] : []
    }),
  )

  const title = document.number ? `${text(TITLES[kind])} ${document.number}` : text(TITLES[kind])
  const date = formatDate(document.documentDate, format)
  const unitCosts = document.lines.some((line) => line.unitCost != null)
  // A receipt's unit cost is what was typed; an issue or a transfer shows the average the stock left at.
  const unitCostLabel: MessageKey = kind === 'receipt' || opening ? 'posting.unitCost' : 'journal.column.unitCost'
  const totals = document.lines.flatMap((line) => (line.totalCost ? [line.totalCost] : []))
  const totalCosts = totals.length > 0
  const sums = totalsByCurrency(totals).map(({ currency, total }) =>
    total === null ? (
      <span key={currency}>{missing}</span>
    ) : (
      <span key={currency} className="journal-total">
        <MoneyText amount={total} currency={currency} />
      </span>
    ),
  )
  const fields: [MessageKey, string][] = [
    ['journal.column.number', document.number ?? missing],
    ['journal.column.date', date],
    ...(transfer
      ? ([
          ['posting.from', warehouseName(document.warehouseId)],
          ['posting.to', warehouseName(document.targetWarehouseId)],
        ] as [MessageKey, string][])
      : ([['form.field.warehouse', warehouseName(document.warehouseId)]] as [MessageKey, string][])),
    ...(document.supplierName ? ([['form.field.supplier', document.supplierName]] as [MessageKey, string][]) : []),
    ...(document.supplierDocumentNumber
      ? ([['form.field.supplierDocument', document.supplierDocumentNumber]] as [MessageKey, string][])
      : []),
    // A document posted before the name was recorded has none.
    ...(document.employeeName ? ([['employee.label', document.employeeName]] as [MessageKey, string][]) : []),
  ]

  return (
    <>
      <DocumentHeading
        title={title}
        date={date}
        status={
          cancelled
            ? { state: 'cancelled', text: text('journal.status.cancelled') }
            : { state: 'posted', text: text('sales.status.posted') }
        }
        unsaved={false}
      />

      <div className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
        {opening && (
          <OpeningToolbar
            document={document}
            cancelling={cancelling}
            onCreate={onCreate}
            onMovements={() => setMovements(true)}
          />
        )}
        {kind === 'receipt' && (
          <CancelReceiptButton
            document={document}
            products={products}
            warehouse={warehouses.find((warehouse) => warehouse.id === document.warehouseId)?.name}
            onChange={onChange}
          />
        )}
        {onPaper && <FormButton text={text('reports.print')} busy={job.waiting} onClick={job.print} />}
        <span className="journal-toolbar-end">{close}</span>
      </div>
      <PrintNotices job={job} />
      {kind === 'receipt' && printedAt && (
        <ReceiptPrint
          document={document}
          products={products}
          series={lineSeries}
          warehouse={warehouseName(document.warehouseId)}
          company={company}
          printedAt={printedAt}
        />
      )}
      {transfer && printedAt && (
        <TransferPrint
          document={document}
          products={products}
          series={lineSeries}
          from={warehouseName(document.warehouseId)}
          to={warehouseName(document.targetWarehouseId)}
          company={company}
          printedAt={printedAt}
        />
      )}

      {cancelled ? (
        kind === 'receipt' ? (
          <CancelledReceiptNotice document={document} />
        ) : (
          <CancelledNotice document={document} />
        )
      ) : (
        <LockedNotice>{text(opening ? 'openingStock.locked' : 'stockDoc.locked')}</LockedNotice>
      )}
      {opening && (
        <CancelRefusal
          document={document}
          cancelling={cancelling}
          products={products}
          warehouse={warehouseName(document.warehouseId)}
          openItem={openItem}
        />
      )}
      {document.lines.map((line) =>
        costsNothing(kind, line) ? (
          <Banner key={line.lineNo} role="alert">
            <WarnIcon />
            {intl.formatMessage(message(kind === 'receipt' ? 'stockDoc.zeroCost.receipt' : 'stockDoc.zeroCost.issue'), {
              line: line.lineNo,
              product: productText(products[line.productId], missing),
            })}
          </Banner>
        ) : null,
      )}

      <div className="document-fields">
        {fields.map(([label, value]) => (
          <label key={label}>
            {text(label)}
            <input type="text" readOnly value={value} />
          </label>
        ))}
        {document.salesOrder && (
          <div>
            <span>{text('journal.column.order')}</span>
            <OrderLink order={document.salesOrder} openItem={openItem} />
          </div>
        )}
      </div>

      <div role="tablist" className="document-tabs">
        <button type="button" role="tab" id={`${ids}tab`} aria-selected="true" aria-controls={`${ids}panel`}>
          {intl.formatMessage(message('form.tab.products'), { n: document.lines.length })}
        </button>
      </div>
      <div role="tabpanel" id={`${ids}panel`} aria-labelledby={`${ids}tab`} className="line-panel">
        <table className="document-lines" data-cards>
          <thead>
            <tr>
              <th>{text('form.line.no')}</th>
              <th>{text('form.line.product')}</th>
              <th className="amount">{text('posting.quantity')}</th>
              {unitCosts && <th className="amount">{text(unitCostLabel)}</th>}
              {totalCosts && <th className="amount">{text('journal.column.totalCost')}</th>}
            </tr>
          </thead>
          <tbody>
            {document.lines.map((line, index) => (
              <tr key={line.lineNo}>
                <td data-card="index">{line.lineNo}</td>
                <td data-card="title" data-label={text('form.line.product')}>
                  <ProductName product={products[line.productId]} />
                  {series.has(line.characteristicId ?? '') && <SeriesText name={series.get(line.characteristicId!)!} />}
                  {cancelling.moved.includes(index) && (
                    <small className="field-note">{text('openingStock.note.movedLater')}</small>
                  )}
                </td>
                <td className="amount" data-label={text('posting.quantity')}>
                  {quantityText(intl, format, line.quantity, products[line.productId]?.unit ?? null)}
                </td>
                {unitCosts && (
                  <td className="amount" data-label={text(unitCostLabel)}>
                    {line.unitCost != null ? formatQuantity(line.unitCost, format) : missing}
                    {costsNothing(kind, line) && <ZeroCostNote />}
                  </td>
                )}
                {totalCosts && (
                  <td className="amount" data-label={text('journal.column.totalCost')}>
                    {line.totalCost ? <MoneyText amount={line.totalCost.amount} currency={line.totalCost.currency} /> : missing}
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      {(document.comment || totalCosts) && (
        <div className="document-foot">
          {document.comment ? (
            <fieldset className="form-body">
              <label>
                {text('form.field.comment')}
                <textarea readOnly rows={2} value={document.comment} />
              </label>
            </fieldset>
          ) : null}
          {totalCosts && (
            <dl className="document-totals">
              <dt>{text('journal.column.totalCost')}</dt>
              <dd>{sums}</dd>
            </dl>
          )}
        </div>
      )}

      {cancelling.asking && (
        <CancelQuestion
          document={document}
          cancelling={cancelling}
          title={title}
          date={date}
          warehouse={warehouseName(document.warehouseId)}
          amount={totalCosts ? sums : null}
        />
      )}
      {opening && cancelling.employee.list && (
        <EmployeeDialogs
          choice={cancelling.employee}
          warehouseId={document.warehouseId ?? ''}
          place={warehouseName(document.warehouseId)}
        />
      )}
      {movements && (
        <OpeningMovements
          document={document}
          products={products}
          warehouse={warehouseName(document.warehouseId)}
          onClose={() => setMovements(false)}
        />
      )}
    </>
  )
}
