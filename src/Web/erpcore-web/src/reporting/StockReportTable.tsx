import { useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { unitName } from '../catalog/unitName'
import { useDisplayFormat } from '../i18n/displayFormat'
import { message, type MessageKey } from '../i18n/locale'
import { amount, type StockReport, type StockRow } from './api'
import { quantityText } from './quantityText'
import type { StockSettings } from './stockSettings'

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

  const rows = new Map<string, StockRow[]>()
  for (const row of report.rows) {
    // Only the "no warehouse" line has no id.
    const id = (byWarehouse ? row.warehouseId : row.productId) ?? ''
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
  const count = (quantity: string | null, unit: string | null, label: string) =>
    figure(
      quantity ?? '0',
      <>
        {quantityText(intl, format, quantity, null)}
        {quantity !== null && unit && <span className="unit">{` ${unitName(intl, unit)}`}</span>}
      </>,
      { 'data-label': label },
    )
  const quantityLabel = (quantity: string | null, unit: string | null) =>
    quantity !== null && unit ? `${t('reports.column.quantity')}, ${unitName(intl, unit)}` : t('reports.column.quantity')
  const figures = (
    line: { quantity: string | null; unit: string | null; reserved: string | null; free: string | null },
    value: string | null,
  ) => (
    <>
      {showQuantity && count(line.quantity, line.unit, quantityLabel(line.quantity, line.unit))}
      {reservations && (
        <>
          {count(line.reserved, line.unit, t('reports.column.reserved'))}
          {count(line.free, line.unit, t('reports.column.free'))}
        </>
      )}
      {showValue && value != null && figure(value, amount(value, format), { 'data-card': 'aside' })}
    </>
  )

  return (
    <table className="stock-report" role="table" data-cards>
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
      {report.groups.map((group) => {
        const id = group.id ?? ''
        const name = byWarehouse ? warehouseName(group.id, group.name) : group.name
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
              {figures(group, group.value)}
            </tr>
            {settings.detailRows &&
              open &&
              rows.get(id)?.map((row) => (
                <tr key={`${row.warehouseId}.${row.productId}`} role="row" className="detail">
                  <td role="cell" data-card="title">
                    {byWarehouse ? row.productName : warehouseName(row.warehouseId, row.warehouseName)}
                  </td>
                  {figures(row, row.value)}
                </tr>
              ))}
          </tbody>
        )
      })}
      {settings.grandTotals && (
        <tfoot role="rowgroup">
          <tr role="row" className="total">
            <td role="cell" data-card="title">
              {t('reports.total')}
            </td>
            {figures(
              {
                quantity: report.totalQuantity,
                unit: report.totalUnit,
                reserved: report.totalReserved,
                free: report.totalFree,
              },
              report.totalValue,
            )}
          </tr>
        </tfoot>
      )}
    </table>
  )
}
