import { useEffect, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { ForbiddenError } from '../auth/apiFetch'
import { can } from '../auth/session'
import { useDocuments } from '../components/documentWindows'
import { ExportLinks } from '../components/ExportLinks'
import { EmptyState, LoadError, NoPermission, Skeleton } from '../components/states'
import { usePhone } from '../components/usePhone'
import { useWindowState } from '../components/windowContext'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatDateTime } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { useRecordSummaries } from '../metadata/useRecordNames'
import { quantityText } from '../reporting/quantityText'
import { ReportFrame } from '../reporting/ReportFrame'
import { NOTHING_PICKED, ReportReference, type Picked } from '../reporting/ReportPickers'
import { useCompanyToday } from '../today'
import {
  differencesExportLink,
  listDifferences,
  type DifferenceAction,
  type DifferencePage,
  type DifferenceRow,
} from './differences'
import { isPositive, REASONS } from './transit'
import { TransitMarks } from './TransitMark'
import { useInventoryFailure } from './useInventoryFailure'
import { useWarehouses } from './useWarehouses'

/** A cell with nothing to say. */
const NONE = '—'

/** The rows of one page, the first and each further one. */
const PAGE = 100

/** What an action is called in "Who and when". A receipt after the first one may take nothing in (damaged goods only sent back). */
function actionKey(action: DifferenceAction, later: boolean): MessageKey {
  switch (action.action) {
    case 'received':
      return later ? 'differences.action.laterReceipt' : 'differences.action.received'
    case 'return_confirmed':
      return 'differences.action.returnConfirmed'
    case 'returned':
      return 'differences.action.returned'
    case 'written_off':
      return 'differences.action.writtenOff'
  }
}

type Shown = { query: string; page: DifferencePage; rows: DifferenceRow[]; next: string | null }

/**
 * "Transfer differences and losses": every sent line that arrived short or damaged, or was sent back or written off, what became
 * of it and who recorded it. It reads only. The server leaves every cost out for a member who may not see costs, and the screen
 * then has no cost column or total.
 */
export function TransferDifferences() {
  const intl = useIntl()
  const format = useDisplayFormat()
  const phone = usePhone()
  const failure = useInventoryFailure()
  const { user } = useAuth()
  const { visit } = useWindowState()
  const warehouses = useWarehouses()
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [fromWarehouseId, setFromWarehouseId] = useState('')
  const [toWarehouseId, setToWarehouseId] = useState('')
  const [product, setProduct] = useState<Picked>(NOTHING_PICKED)
  const [reason, setReason] = useState('')
  const documents = useDocuments()
  const [generation, setGeneration] = useState(0)
  const [shown, setShown] = useState<Shown | null>(null)
  const [more, setMore] = useState<'idle' | 'loading' | 'failed'>('idle')
  const [error, setError] = useState<{ forbidden: boolean; text: string; cause: unknown } | null>(null)
  // The report waits for the company's date; without an answer the server's own defaults apply.
  const [calendarRead, setCalendarRead] = useState(false)
  useCompanyToday((date) => {
    setCalendarRead(true)
    if (!date) return
    setFrom((value) => value || `${date.slice(0, 8)}01`)
    setTo((value) => value || date)
  })

  const parameters = new URLSearchParams()
  if (from) parameters.set('from', from)
  if (to) parameters.set('to', to)
  if (fromWarehouseId) parameters.set('fromWarehouseId', fromWarehouseId)
  if (toWarehouseId) parameters.set('toWarehouseId', toWarehouseId)
  if (product.id) parameters.set('productId', product.id)
  if (reason) parameters.set('reason', reason)
  const query = parameters.toString()
  const backwards = from !== '' && to !== '' && from > to

  useEffect(() => {
    if (!calendarRead || backwards) return
    const abort = new AbortController()
    const request = new URLSearchParams(query)
    request.set('limit', String(PAGE))
    // Read again on return to the window, the report comes back as long as it was, not cut back to its first page.
    const wanted = shown?.query === query ? shown.rows.length : 0
    const read = async () => {
      let page = await listDifferences(request, abort.signal)
      const rows = [...page.items]
      while (page.nextCursor && rows.length < wanted && !abort.signal.aborted) {
        request.set('cursor', page.nextCursor)
        page = await listDifferences(request, abort.signal)
        rows.push(...page.items)
      }
      return { page, rows }
    }
    read().then(
      ({ page, rows }) => {
        if (abort.signal.aborted) return
        setError(null)
        setMore('idle')
        setShown({ query, page, rows, next: page.nextCursor })
      },
      (cause: unknown) => {
        if (abort.signal.aborted) return
        setShown(null)
        setError({ forbidden: cause instanceof ForbiddenError, text: failure(cause).text, cause })
      },
    )
    return () => abort.abort()
    // The failure text reads the locale; a language change must not reload the report.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [query, generation, visit, calendarRead, backwards])

  const current = !backwards && shown?.query === query ? shown : null
  const report = current?.page ?? null
  const rows = current?.rows ?? []
  const products = useRecordSummaries(
    'product',
    rows.map((row) => row.productId),
  )

  const t = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const missing = t('sales.missing')
  const warehouseName = (id: string) => warehouses.find((warehouse) => warehouse.id === id)?.name ?? missing
  const productName = (id: string) => products[id]?.name || missing
  const seesCost = report?.writtenOffCost !== undefined
  const reasonText = (row: DifferenceRow) => row.reasons.map((code) => (REASONS[code] ? t(REASONS[code]) : code)).join(', ')

  /** A quantity of the row with its unit; a dash where there is none. */
  const quantity = (row: DifferenceRow, value: string | undefined) =>
    value !== undefined && isPositive(value) ? quantityText(intl, format, value, products[row.productId]?.unit || null) : NONE

  const some = (value: string | undefined): value is string => value !== undefined && isPositive(value)

  const neverArrived = (row: DifferenceRow) =>
    some(row.neverArrived) && (
      <small className="differences-part">{t('differences.neverArrived', { quantity: quantity(row, row.neverArrived) })}</small>
    )

  const goingBack = (row: DifferenceRow) =>
    some(row.goingBack) && (
      <span className="differences-part">
        <TransitMarks marks={['back']} />
        {row.goingBack !== row.stillOpen && <small>{quantity(row, row.goingBack)}</small>}
      </span>
    )

  const who = (row: DifferenceRow) =>
    [row.recorded, row.last].map(
      (action, index) =>
        action && (
          <span className="differences-who" key={index}>
            {[`${t(actionKey(action, index > 0))} ${formatDateTime(action.at, format)}`, action.by].join(' · ')}
          </span>
        ),
    )

  const documentButton = (row: DifferenceRow) => (
    <button type="button" className="journal-number plain" onClick={() => documents.open({ type: 'transfer', id: row.documentId })}>
      {row.number || missing}
    </button>
  )

  const route = (row: DifferenceRow) =>
    t('differences.route', { from: warehouseName(row.fromWarehouseId), to: warehouseName(row.toWarehouseId) })

  const lossCost = (row: DifferenceRow) => (some(row.writtenOff) ? row.writtenOffCost : undefined)
  const openCost = (row: DifferenceRow) => (some(row.stillOpen) ? row.stillOpenCost : undefined)

  const table = (
    <table className="differences-table">
      <thead>
        <tr>
          <th className="text" rowSpan={2}>{t('differences.column.document')}</th>
          <th className="text" rowSpan={2}>{t('differences.column.product')}</th>
          <th className="text" rowSpan={2}>{t('differences.column.reason')}</th>
          <th colSpan={2} scope="colgroup">{t('differences.column.atReceipt')}</th>
          <th colSpan={5} scope="colgroup">{t('differences.column.happened')}</th>
          {seesCost && <th rowSpan={2}>{t('differences.column.loss')}</th>}
          {seesCost && <th rowSpan={2}>{t('differences.column.open')}</th>}
          <th className="text" rowSpan={2}>{t('differences.column.who')}</th>
        </tr>
        <tr>
          <th>{t('differences.column.short')}</th>
          <th>{t('differences.column.damaged')}</th>
          <th>{t('differences.column.takenIn')}</th>
          <th>{t('differences.column.sentBack')}</th>
          <th>{t('differences.column.writtenOff')}</th>
          <th>{t('differences.column.writtenOffOn')}</th>
          <th>{t('differences.column.stillOpen')}</th>
        </tr>
      </thead>
      <tbody>
        {rows.map((row) => (
          <tr key={row.id}>
            <td className="text">
              {documentButton(row)} <small>{formatDate(row.sentDate, format)}</small>
              <small className="differences-part">{route(row)}</small>
            </td>
            <td className="text">{productName(row.productId)}</td>
            <td className="text">
              <strong>{reasonText(row)}</strong>
              {row.note && <small className="differences-part">{row.note}</small>}
            </td>
            <td>{quantity(row, row.short)}</td>
            <td>{quantity(row, row.damaged)}</td>
            <td>{quantity(row, row.takenIn)}</td>
            <td>
              {quantity(row, row.sentBack)}
              {neverArrived(row)}
            </td>
            <td>{quantity(row, row.writtenOff)}</td>
            <td>{row.writtenOffOn ? formatDate(row.writtenOffOn, format) : NONE}</td>
            <td>
              {quantity(row, row.stillOpen)}
              {goingBack(row)}
            </td>
            {seesCost && <td>{lossCost(row) ? <MoneyText amount={lossCost(row)!.amount} currency="" /> : NONE}</td>}
            {seesCost && <td>{openCost(row) ? <MoneyText amount={openCost(row)!.amount} currency="" /> : NONE}</td>}
            <td className="text">{who(row)}</td>
          </tr>
        ))}
      </tbody>
      {report && seesCost && (
        <tfoot>
          <tr>
            <th className="text" scope="row" colSpan={10}>{t('differences.total')}</th>
            <td>
              <MoneyText amount={report.writtenOffCost!.amount} currency="" />
            </td>
            <td>
              <MoneyText amount={report.stillOpenCost!.amount} currency="" />
            </td>
            <td />
          </tr>
        </tfoot>
      )}
    </table>
  )

  const figure = (label: MessageKey, row: DifferenceRow, value: string | undefined, extra?: ReactNode) =>
    some(value) && (
      <p>
        {t(label)} {quantity(row, value)}
        {extra}
      </p>
    )

  const money = (label: MessageKey, value: { amount: string; currency: string }) => (
    <span className="differences-money">
      {[t(label), ''].join(': ')}
      <MoneyText amount={value.amount} currency={value.currency} />
    </span>
  )

  const cards = (
    <>
      <ul className="differences-cards">
        {rows.map((row) => (
          <li key={row.id}>
            <header>
              {documentButton(row)} <span className="muted">{formatDate(row.sentDate, format)}</span>
              <span className="muted differences-route">{route(row)}</span>
            </header>
            <p>
              <strong>{productName(row.productId)}</strong>
            </p>
            <p className="muted">{[reasonText(row), row.note].filter(Boolean).join(' · ')}</p>
            <div className="differences-found">
              {figure('differences.column.short', row, row.short)}
              {figure('differences.column.damaged', row, row.damaged)}
            </div>
            {figure('differences.column.takenIn', row, row.takenIn)}
            {figure('differences.column.sentBack', row, row.sentBack, neverArrived(row))}
            {figure(
              'differences.column.writtenOff',
              row,
              row.writtenOff,
              row.writtenOffOn && ` · ${formatDate(row.writtenOffOn, format)}`,
            )}
            {figure('differences.column.stillOpen', row, row.stillOpen, goingBack(row))}
            {lossCost(row) && <p>{money('differences.column.loss', lossCost(row)!)}</p>}
            {openCost(row) && <p>{money('differences.column.open', openCost(row)!)}</p>}
            <p className="muted">{who(row)}</p>
          </li>
        ))}
      </ul>
      {report && seesCost && (
        <div className="differences-totals">
          {money('differences.column.loss', report.writtenOffCost!)}
          {money('differences.column.open', report.stillOpenCost!)}
        </div>
      )}
    </>
  )

  const remaining = report ? Math.max(report.count - rows.length, 0) : 0

  function generate() {
    setError(null)
    setMore('idle')
    setShown(null)
    setGeneration((value) => value + 1)
  }

  function showMore(base: Shown) {
    const request = new URLSearchParams(base.query)
    request.set('cursor', base.next!)
    request.set('limit', String(PAGE))
    setMore('loading')
    listDifferences(request).then(
      (page) => {
        // The report may have been made again meanwhile: its rows are not these.
        setShown((latest) =>
          latest === base ? { ...base, rows: [...base.rows, ...page.items], next: page.nextCursor } : latest,
        )
        setMore('idle')
      },
      () => setMore('failed'),
    )
  }

  const warehouseSelect = (label: MessageKey, value: string, onChange: (id: string) => void) => (
    <label>
      {t(label)}
      <select value={value} onChange={(event) => onChange(event.target.value)}>
        <option value="">{t('reports.stock.allWarehouses')}</option>
        {warehouses.map((warehouse) => (
          <option key={warehouse.id} value={warehouse.id}>
            {warehouse.name}
          </option>
        ))}
      </select>
    </label>
  )

  return (
    <ReportFrame
      title={t('nav.item.transferDifferences')}
      currency={report?.currency}
      busy={!report && !error && !backwards}
      answer={report}
      rows={report?.count}
      summary={
        report
          ? [
              from && to && t('reports.summary.period', { from: formatDate(from, format), to: formatDate(to, format) }),
              fromWarehouseId && t('differences.summary.from', { name: warehouseName(fromWarehouseId) }),
              toWarehouseId && t('differences.summary.to', { name: warehouseName(toWarehouseId) }),
              product.id && t('differences.summary.product', { name: product.label }),
              reason && t('differences.summary.reason', { name: t(REASONS[reason]!) }),
            ]
          : []
      }
      onGenerate={generate}
      exports={
        can(user, 'reporting.export') && (
          <span className="exports">
            <ExportLinks href={(type) => differencesExportLink(type, query)} />
          </span>
        )
      }
      parameters={
        <>
          <label>
            {t('reports.from')}
            <input type="date" value={from} onChange={(event) => setFrom(event.target.value)} />
          </label>
          <label>
            {t('reports.to')}
            <input type="date" value={to} onChange={(event) => setTo(event.target.value)} />
          </label>
          {warehouseSelect('posting.from', fromWarehouseId, setFromWarehouseId)}
          {warehouseSelect('posting.to', toWarehouseId, setToWarehouseId)}
          <ReportReference entity="product" name={t('differences.column.product')} picked={product} onPick={setProduct} />
          <label>
            {t('transit.reason')}
            <select value={reason} onChange={(event) => setReason(event.target.value)}>
              <option value="">{t('journal.filter.statusAll')}</option>
              {Object.entries(REASONS).map(([code, key]) => (
                <option key={code} value={code}>
                  {t(key)}
                </option>
              ))}
            </select>
          </label>
        </>
      }
    >
      {backwards && (
        <p role="alert" className="error">
          {t('trialBalance.periodOrder')}
        </p>
      )}
      {error &&
        !backwards &&
        (error.forbidden ? (
          <NoPermission text={t('reports.forbidden')} />
        ) : (
          <LoadError text={t('reports.failed', { reason: error.text })} cause={error.cause} onRetry={generate} />
        ))}
      {!report && !error && !backwards && <Skeleton />}
      {report && rows.length === 0 && (
        <EmptyState title={t('differences.empty')}>
          <p>{t('differences.empty.hint')}</p>
        </EmptyState>
      )}
      {report && rows.length > 0 && (phone ? cards : table)}

      {current && report && current.next && remaining > 0 && (
        <div className="report-more">
          {more === 'failed' && <span role="alert">{t('reports.product.moreFailed')}</span>}
          <button type="button" className="journal-button" disabled={more === 'loading'} onClick={() => showMore(current)}>
            {more === 'loading'
              ? t('reports.product.loadingMore')
              : t('reports.product.showMore', { n: Math.min(remaining, PAGE) })}
          </button>
          <span className="muted">{t('reports.product.showing', { a: rows.length, b: report.count })}</span>
        </div>
      )}
      {report && remaining > 0 && (
        <p className="report-print-note">{t('reports.product.printPartial', { a: rows.length, b: report.count })}</p>
      )}
    </ReportFrame>
  )
}
