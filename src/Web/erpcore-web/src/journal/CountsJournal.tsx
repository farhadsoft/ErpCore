import { useState } from 'react'
import { useIntl } from 'react-intl'
import { ListExportLinks } from '../components/ListExportLinks'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDateTime } from '../i18n/format'
import { message } from '../i18n/locale'
import { COUNT_LIMIT, listCounts, type CountSummary } from '../inventory/api'
import { useWarehouses } from '../inventory/useWarehouses'
import { LIST_EXPORTS } from '../reporting/api'
import { PeriodPopover, STATUS_OPTIONS, StatusSelect, WarehouseSelect } from './JournalFilters'
import type { JournalActions } from './JournalToolbar'
import { JournalView } from './JournalView'
import { ALL_TIME, periodRange, type PeriodChoice } from './period'
import { seenCount, useJournal } from './useJournal'

/**
 * The stock count journal. A count is posted from its form, where its lines are on screen: posting adjusts stock and
 * cannot be undone.
 */
export function CountsJournal({ onOpen, onCreate }: { onOpen: (id: string) => void; onCreate: () => void }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const warehouses = useWarehouses()
  const [period, setPeriod] = useState<PeriodChoice>(ALL_TIME)
  const [status, setStatus] = useState<'draft' | 'posted' | ''>('')
  const [warehouseId, setWarehouseId] = useState('')
  const [selected, setSelected] = useState<string | null>(null)
  const range = periodRange(period)

  const journal = useJournal<CountSummary>(
    `counts|${range.from}|${range.to}|${status}|${warehouseId}`,
    async (_cursor, signal) => {
      const rows = await listCounts(range, status, warehouseId, signal)
      // A full answer may not be every count: the filter row then says "500+".
      return { rows, next: null, capped: rows.length === COUNT_LIMIT }
    },
    'journal.forbidden',
  )

  const actions: JournalActions = { create: { kind: 'live', onClick: onCreate } }
  const warehouseName = (row: CountSummary) =>
    warehouses.find((warehouse) => warehouse.id === row.warehouseId)?.name ?? intl.formatMessage(message('sales.missing'))
  const current = journal.rows.find((row) => row.id === selected)

  return (
    <JournalView
      title="nav.item.stocktaking"
      count="journal.count.documents"
      seen={seenCount(journal)}
      actions={actions}
      selected={current && `${formatDateTime(current.createdAt, format)} · ${warehouseName(current)}`}
      filters={
        <>
          <PeriodPopover value={period} onChange={setPeriod} />
          <StatusSelect value={status} options={STATUS_OPTIONS.counts} onChange={setStatus} />
          <WarehouseSelect value={warehouseId} options={warehouses} onChange={setWarehouseId} />
        </>
      }
      exports={<ListExportLinks list={LIST_EXPORTS.counts} filters={{ from: range.from, to: range.to, status, warehouseId }} />}
      columns={[
        { label: 'journal.column.date', cell: (row) => formatDateTime(row.createdAt, format) },
        { label: 'journal.column.warehouse', cell: warehouseName },
        { label: 'journal.column.lines', numeric: true, cell: (row) => row.lineCount },
      ]}
      rows={journal.rows}
      rowKey={(row) => row.id}
      state={{ of: (row) => row.status, legend: ['posted', 'draft'] }}
      selection={{ key: selected, onSelect: (row) => setSelected(row.id), onOpen: (row) => onOpen(row.id) }}
      loading={journal.loading}
      error={journal.error}
      cause={journal.cause}
      onRetry={journal.reload}
      filtered={period.kind !== 'all' || status !== '' || warehouseId !== ''}
      onClear={() => {
        setPeriod(ALL_TIME)
        setStatus('')
        setWarehouseId('')
      }}
    />
  )
}
