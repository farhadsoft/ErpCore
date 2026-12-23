import { useEffect, useId, useRef, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { ProductName } from '../catalog/ProductName'
import { productText } from '../catalog/productText'
import { Banner, LoadError, LockedNotice, Skeleton } from '../components/states'
import { DocumentHeading, FormButton, useDocumentKeys } from '../documents/DocumentChrome'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { totalsByCurrency } from '../journal/decimal'
import { WarnIcon, ZeroCostNote } from '../journal/ZeroCostNote'
import { useRecordSummaries } from '../metadata/useRecordNames'
import { quantityText } from '../reporting/quantityText'
import { getStockDocument, type PostingKind, type StockDocument, type StockDocumentLine } from './api'
import { useInventoryFailure } from './useInventoryFailure'
import { useWarehouses } from './useWarehouses'

const TITLES: Record<PostingKind, MessageKey> = {
  receipt: 'nav.item.goodsReceipt',
  issue: 'nav.item.goodsIssue',
  transfer: 'nav.item.transfer',
}

const isZero = (value: string) => !/[1-9]/.test(value)

/** A receipt's line is free when its unit cost is 0; an issue or a transfer when nothing was costed out. */
function costsNothing(kind: PostingKind, line: StockDocumentLine): boolean {
  if (kind === 'receipt') return line.unitCost != null && isZero(line.unitCost)
  return line.totalCost != null && isZero(line.totalCost.amount)
}

type Props = { kind: PostingKind; id: string; onClose: () => void }

/** A posted stock document, read only. */
export function StockDocumentView({ kind, id, onClose }: Props) {
  const intl = useIntl()
  const reason = useInventoryFailure()
  const [loaded, setLoaded] = useState<StockDocument | null>(null)
  const [failed, setFailed] = useState<{ reason: string; cause: unknown } | null>(null)
  const [attempt, setAttempt] = useState(0)
  const section = useRef<HTMLElement>(null)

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

  useDocumentKeys(section, { close: onClose })

  const close = <FormButton text={intl.formatMessage(message('form.close'))} shortcut="close" onClick={onClose} />

  return (
    <section className="records document" ref={section}>
      {loaded ? (
        <Posted kind={kind} document={loaded} close={close} />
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

function Posted({ kind, document, close }: { kind: PostingKind; document: StockDocument; close: ReactNode }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const ids = useId()
  const warehouses = useWarehouses()
  const products = useRecordSummaries(
    'product',
    document.lines.map((line) => line.productId),
  )
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  const missing = text('sales.missing')
  const warehouseName = (id: string | null) => warehouses.find((warehouse) => warehouse.id === id)?.name ?? missing

  const title = document.number ? `${text(TITLES[kind])} ${document.number}` : text(TITLES[kind])
  const date = formatDate(document.documentDate, format)
  const unitCosts = document.lines.some((line) => line.unitCost != null)
  // A receipt's unit cost is what was typed; an issue or a transfer shows the average the stock left at.
  const unitCostLabel: MessageKey = kind === 'receipt' ? 'posting.unitCost' : 'journal.column.unitCost'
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
    ...(kind === 'transfer'
      ? ([
          ['posting.from', warehouseName(document.warehouseId)],
          ['posting.to', warehouseName(document.targetWarehouseId)],
        ] as [MessageKey, string][])
      : ([['form.field.warehouse', warehouseName(document.warehouseId)]] as [MessageKey, string][])),
  ]

  return (
    <>
      <DocumentHeading title={title} date={date} status={{ state: 'posted', text: text('sales.status.posted') }} unsaved={false} />

      <div className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
        <span className="journal-toolbar-end">{close}</span>
      </div>

      <LockedNotice>{text('stockDoc.locked')}</LockedNotice>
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
            {document.lines.map((line) => (
              <tr key={line.lineNo}>
                <td data-card="index">{line.lineNo}</td>
                <td data-card="title" data-label={text('form.line.product')}>
                  <ProductName product={products[line.productId]} />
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
    </>
  )
}
