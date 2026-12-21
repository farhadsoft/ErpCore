import { useState } from 'react'
import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { amount, type StockReport, type StockRow } from './api'
import type { StockSettings } from './stockSettings'

const FOLD = { open: '▾', closed: '▸' }

/** The balances in groups that fold: a group's line carries the server's subtotal, open or closed. */
export function StockReportTable({ report, settings }: { report: StockReport; settings: StockSettings }) {
  const intl = useIntl()
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const format = useDisplayFormat()
  const [closed, setClosed] = useState<ReadonlySet<string>>(new Set())
  const byWarehouse = report.groupBy === 'warehouse'

  // The figures of open orders are quantities, so they go with that indicator; a past date has none.
  const reservations = settings.quantity && report.totalReserved != null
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

  const figure = (value: string, text: string) => (
    <td className={settings.negativeRed && Number(value) < 0 ? 'negative' : undefined}>{text}</td>
  )
  const count = (quantity: string) => figure(quantity, formatQuantity(quantity, format))
  const figures = (quantity: string, value: string, reserved: string | null, free: string | null) => (
    <>
      {settings.quantity && count(quantity)}
      {reservations && (
        <>
          {count(reserved ?? '0')}
          {count(free ?? '0')}
        </>
      )}
      {settings.value && figure(value, amount(value, format))}
    </>
  )

  return (
    <table className="stock-report">
      <thead>
        <tr>
          <th>{t(byWarehouse ? 'reports.stock.column.warehouseProduct' : 'reports.stock.column.productWarehouse')}</th>
          {settings.quantity && <th>{t('reports.column.quantity')}</th>}
          {reservations && (
            <>
              <th>{t('reports.column.reserved')}</th>
              <th>{t('reports.column.free')}</th>
            </>
          )}
          {settings.value && <th>{t('reports.column.value')}</th>}
        </tr>
      </thead>
      {report.groups.map((group) => {
        const id = group.id ?? ''
        const name = byWarehouse ? warehouseName(group.id, group.name) : group.name
        const open = !closed.has(id)
        return (
          <tbody key={id}>
            <tr className="group">
              <th scope="row">
                {settings.detailRows ? (
                  <button type="button" aria-expanded={open} onClick={() => toggle(id)}>
                    <span aria-hidden="true">{open ? FOLD.open : FOLD.closed}</span> {name}
                  </button>
                ) : (
                  name
                )}
              </th>
              {figures(group.quantity, group.value, group.reserved, group.free)}
            </tr>
            {settings.detailRows &&
              open &&
              rows.get(id)?.map((row) => (
                <tr key={`${row.warehouseId}.${row.productId}`} className="detail">
                  <td>{byWarehouse ? row.productName : warehouseName(row.warehouseId, row.warehouseName)}</td>
                  {figures(row.quantity, row.value, row.reserved, row.free)}
                </tr>
              ))}
          </tbody>
        )
      })}
      {settings.grandTotals && (
        <tfoot>
          <tr className="total">
            <td>{t('reports.total')}</td>
            {figures(report.totalQuantity, report.totalValue, report.totalReserved, report.totalFree)}
          </tr>
        </tfoot>
      )}
    </table>
  )
}
