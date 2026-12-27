import { Fragment, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { unitName } from '../catalog/unitName'
import { useDisplayFormat } from '../i18n/displayFormat'
import { message, type MessageKey } from '../i18n/locale'
import { byState, bySeries, nothingToSell, type StateQuantity } from '../series/parts'
import { NothingToSell, StateLine } from '../series/StockMarks'
import { amount, type StockReport, type StockRow, type WayDirection } from './api'
import { quantityText } from './quantityText'
import type { StockSettings } from './stockSettings'
import { WAY_TITLE } from './wayTitle'

const FOLD = { open: '▾', closed: '▸' }

/** The balances in groups that fold: a group's line carries the server's subtotal, open or closed. */
export function StockReportTable({ report, settings }: { report: StockReport; settings: StockSettings }) {
  const intl = useIntl()
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const format = useDisplayFormat()
  const [closed, setClosed] = useState<ReadonlySet<string>>(new Set())
  const byWarehouse = report.groupBy === 'warehouse'

  // Without the right to see costs the server sends no value: the quantity is then the only figure, whatever was remembered.
  const showValue = settings.value && report.totalValue != null
  const showQuantity = settings.quantity || report.totalValue == null

  // The figures of open orders are quantities, so they go with that indicator; a past date has none.
  // A mixed-unit report has no reserved total, so the rows say too whether there are reservations.
  const reservations =
    showQuantity && (report.totalReserved != null || report.rows.some((row) => row.reserved != null))
  const warehouseName = (id: string | null, name: string) => (id === null ? t('reports.stock.noWarehouse') : name)

  // Goods on the way are in no warehouse: they make groups of their own, never part of a warehouse's or a product's.
  const wayGroups = report.onTheWayGroups ?? []
  const wayApart = report.onTheWayInTotal === false && wayGroups.length > 0
  const wayKey = (warehouseId: string | null, direction: WayDirection) => `way.${warehouseId}.${direction}`

  const rows = new Map<string, StockRow[]>()
  for (const row of report.rows) {
    // Only the "no warehouse" line has no id.
    const id = row.onTheWay
      ? wayKey(row.warehouseId, row.onTheWay)
      : ((byWarehouse ? row.warehouseId : row.productId) ?? '')
    const held = rows.get(id)
    if (held) held.push(row)
    else rows.set(id, [row])
  }

  function toggle(id: string) {
    setClosed((current) => {
      const next = new Set(current)
      if (!next.delete(id)) next.add(id)
      return next
    })
  }

  const figure = (value: string, content: ReactNode, place: { 'data-label'?: string; 'data-card'?: string }) => (
    <td role="cell" className={settings.negativeRed && Number(value) < 0 ? 'negative' : undefined} {...place}>
      {content}
    </td>
  )
  // The unit stands apart: a phone says it once, in the quantity's label, and leaves it off the three figures.
  const count = (quantity: string | null, unit: string | null, label: string, states: readonly StateQuantity[] = []) =>
    figure(
      quantity ?? '0',
      <>
        {quantityText(intl, format, quantity, null)}
        {quantity !== null && unit && <span className="unit">{` ${unitName(intl, unit)}`}</span>}
        <StateLine states={states} figure={(held) => quantityText(intl, format, held, null)} />
      </>,
      { 'data-label': label },
    )
  const quantityLabel = (quantity: string | null, unit: string | null) =>
    quantity !== null && unit ? `${t('reports.column.quantity')}, ${unitName(intl, unit)}` : t('reports.column.quantity')
  const figures = (
    line: { quantity: string | null; unit: string | null; reserved: string | null; free: string | null },
    value: string | null,
    states?: readonly StateQuantity[],
  ) => (
    <>
      {showQuantity && count(line.quantity, line.unit, quantityLabel(line.quantity, line.unit), states)}
      {reservations && (
        <>
          {count(line.reserved, line.unit, t('reports.column.reserved'))}
          {count(line.free, line.unit, t('reports.column.free'))}
        </>
      )}
      {showValue && value != null && figure(value, amount(value, format), { 'data-card': 'aside' })}
    </>
  )

  const head = (
    <thead role="rowgroup">
      <tr role="row">
        <th role="columnheader" data-card="title">
          {t(byWarehouse ? 'reports.stock.column.warehouseProduct' : 'reports.stock.column.productWarehouse')}
        </th>
        {showQuantity && <th role="columnheader">{t('reports.column.quantity')}</th>}
        {reservations && (
          <>
            <th role="columnheader">{t('reports.column.reserved')}</th>
            <th role="columnheader">{t('reports.column.free')}</th>
          </>
        )}
        {showValue && (
          <th role="columnheader" data-card="aside">
            {t('reports.column.value')}
          </th>
        )}
      </tr>
    </thead>
  )

  const group = (id: string, name: string, line: ReactNode, detail: (row: StockRow) => ReactNode) => {
    const open = !closed.has(id)
    return (
      <tbody key={id} role="rowgroup">
        <tr role="row" className="group">
          <th role="rowheader" scope="row" data-card="title">
            {settings.detailRows ? (
              <button type="button" aria-expanded={open} onClick={() => toggle(id)}>
                <span aria-hidden="true">{open ? FOLD.open : FOLD.closed}</span> {name}
              </button>
            ) : (
              name
            )}
          </th>
          {line}
        </tr>
        {settings.detailRows && open && rows.get(id)?.map(detail)}
      </tbody>
    )
  }

  // A series row holds a quantity only: the server reserves and values by product, not by series.
  const seriesRows = showQuantity && settings.detailRows
  const detailRow = (row: StockRow) => {
    const id = `${row.warehouseId}.${row.productId}`
    const name = byWarehouse ? row.productName : warehouseName(row.warehouseId, row.warehouseName)
    const lines = seriesRows ? bySeries(row.parts) : []
    const open = !closed.has(id)
    const blank = <td role="cell" data-empty="" />

    return (
      <Fragment key={id}>
        <tr role="row" className="detail">
          <td role="cell" data-card="title">
            {lines.length > 0 ? (
              <button type="button" aria-expanded={open} onClick={() => toggle(id)}>
                <span aria-hidden="true">{open ? FOLD.open : FOLD.closed}</span> {name}
              </button>
            ) : (
              name
            )}
            {nothingToSell(row.quantity, row.sellableQuantity) && (
              <>
                {' '}
                <NothingToSell />
              </>
            )}
          </td>
          {figures(row, row.value, byState(row.parts))}
        </tr>
        {open &&
          lines.map((line) => (
            <tr key={line.id ?? ''} role="row" className="detail series-row">
              <td role="cell" data-card="title">
                {line.name ?? t('series.none')}
              </td>
              {count(line.quantity, row.unit, quantityLabel(line.quantity, row.unit), line.states)}
              {reservations && (
                <>
                  {blank}
                  {blank}
                </>
              )}
              {showValue && row.value != null && <td role="cell" data-empty="" data-card="aside" />}
            </tr>
          ))}
      </Fragment>
    )
  }
  const hasSeriesRows = seriesRows && report.rows.some((row) => bySeries(row.parts).length > 0)

  // Nothing is reserved out of goods on the way, so their lines leave those two columns empty.
  const wayFigures = (line: { quantity: string | null; unit: string | null; value: string | null }) => (
    <>
      {showQuantity &&
        (line.quantity === null ? (
          <td role="cell" />
        ) : (
          count(line.quantity, line.unit, quantityLabel(line.quantity, line.unit))
        ))}
      {reservations && (
        <>
          <td role="cell" />
          <td role="cell" />
        </>
      )}
      {showValue && line.value != null && figure(line.value, amount(line.value, format), { 'data-card': 'aside' })}
    </>
  )

  const way = wayGroups.map((total) => {
    const direction = total.onTheWay ?? 'to'
    const title = intl.formatMessage(message(WAY_TITLE[direction]), { name: total.warehouseName ?? '' })
    return group(wayKey(total.warehouseId, direction), title, wayFigures(total), (row) => (
      <tr key={`${row.productId}.${direction}`} role="row" className="detail">
        <td role="cell" data-card="title">
          {row.productName}
        </td>
        {wayFigures(row)}
      </tr>
    ))
  })

  const totalRow = (label: MessageKey, line: ReactNode) => (
    <tfoot role="rowgroup">
      <tr role="row" className="total">
        <td role="cell" data-card="title">
          {t(label)}
        </td>
        {line}
      </tr>
    </tfoot>
  )
  const wayValue = report.onTheWayTotal?.value

  return (
    <>
      <table className="stock-report" role="table" data-cards>
        {head}
        {report.groups.map((total) => {
          const id = total.id ?? ''
          const name = byWarehouse ? warehouseName(total.id, total.name) : total.name
          return group(id, name, figures(total, total.value), detailRow)
        })}
        {!wayApart && way}
        {settings.grandTotals &&
          totalRow(
            'reports.total',
            figures(
              {
                quantity: report.totalQuantity,
                unit: report.totalUnit,
                reserved: report.totalReserved,
                free: report.totalFree,
              },
              report.totalValue,
            ),
          )}
      </table>
      {hasSeriesRows && <p className="stock-report-series-note">{t('reports.stock.seriesNoValue')}</p>}
      {!wayApart && wayGroups.length > 0 && settings.grandTotals && showValue && wayValue != null && (
        <p className="stock-report-way-note">
          {intl.formatMessage(message('reports.stock.way.included'), {
            value: amount(wayValue, format, report.currency),
          })}
        </p>
      )}
      {wayApart && (
        <>
          <h2 className="stock-report-way-title">{t('reports.stock.way.apart')}</h2>
          <table className="stock-report" role="table" data-cards aria-label={t('reports.stock.way.apart')}>
            {head}
            {way}
            {settings.grandTotals &&
              report.onTheWayTotal &&
              totalRow('reports.stock.way.total', wayFigures(report.onTheWayTotal))}
          </table>
        </>
      )}
    </>
  )
}
