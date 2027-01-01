import { useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { ListExportLinks } from '../components/ListExportLinks'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatDateTime } from '../i18n/format'
import { message } from '../i18n/locale'
import { CountSheetDialog } from '../inventory/CountSheetDialog'
import { listCounts, type CountSummary } from '../inventory/api'
import { useWarehouses } from '../inventory/useWarehouses'
import { LIST_EXPORTS } from '../reporting/api'
import { PeriodPopover, STATUS_OPTIONS, StatusSelect, WarehouseSelect } from './JournalFilters'
import type { JournalActions } from './JournalToolbar'
import { JournalView } from './JournalView'
import { linkedPeriod, type ListLink } from './listLink'
import { ALL_TIME, type PeriodChoice } from './period'
import { pagerOf, seenCount, useJournal } from './useJournal'
import { usePeriodRange } from '../today'

/**
 * The stock count journal. A count is posted from its form, where its lines are on screen: posting adjusts stock and
 * cannot be undone.
 */
export function CountsJournal({
  onOpen,
  onCreate,
  initial,
}: {
  onOpen: (id: string) => void
  onCreate?: () => void
  /** A link's own start: the unfinished counts up to a day. */
  initial?: ListLink
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const warehouses = useWarehouses()
  const [period, setPeriod] = useState<PeriodChoice>(() => linkedPeriod(initial) ?? ALL_TIME)
  const [status, setStatus] = useState<'draft' | 'posted' | ''>(initial?.drafts ? 'draft' : '')
  const [warehouseId, setWarehouseId] = useState('')
  const [selected, setSelected] = useState<string | null>(null)
  const [sheet, setSheet] = useState(false)
  const range = usePeriodRange(period)
  // The sheet is a list of products: without the right to read them there is nothing to print.
  const readsProducts = can(useAuth().user, 'catalog.read')

  const journal = useJournal<CountSummary>(
    `counts|${range.from}|${range.to}|${status}|${warehouseId}`,
    (cursor, signal) => listCounts(range, status, warehouseId, cursor, signal),
    'journal.forbidden',
  )

  const actions: JournalActions = {
    ...(onCreate && { create: { kind: 'live', onClick: onCreate } }),
    ...(readsProducts && { print: { kind: 'live', onClick: () => setSheet(true), label: 'count.sheet' } }),
  }
  const filtered = warehouses.find((warehouse) => warehouse.id === warehouseId && warehouse.isActive !== false)
  const warehouseName = (row: CountSummary) =>
    warehouses.find((warehouse) => warehouse.id === row.warehouseId)?.name ?? intl.formatMessage(message('sales.missing'))
  const current = journal.rows.find((row) => row.id === selected)
  const missing = intl.formatMessage(message('sales.missing'))
  // A count without a document date (a draft, or one posted before numbering) is told apart by when it was started.
  const dateOf = (row: CountSummary) =>
    row.documentDate ? formatDate(row.documentDate, format) : formatDateTime(row.createdAt, format)

  return (
    <>
      <JournalView
        title="nav.item.stocktaking"
        count="journal.count.documents"
        seen={seenCount(journal)}
        actions={actions}
        selected={current && (current.number ?? `${dateOf(current)} · ${warehouseName(current)}`)}
        filters={
          <>
            <PeriodPopover value={period} onChange={setPeriod} />
            <StatusSelect value={status} options={STATUS_OPTIONS.counts} onChange={setStatus} />
            <WarehouseSelect value={warehouseId} options={warehouses} onChange={setWarehouseId} />
          </>
        }
        exports={<ListExportLinks list={LIST_EXPORTS.counts} filters={{ from: range.from, to: range.to, status, warehouseId }} />}
        columns={[
          { label: 'journal.column.number', cell: (row) => row.number ?? missing },
          { label: 'journal.column.date', cell: dateOf },
          { label: 'journal.column.warehouse', cell: warehouseName },
          { label: 'journal.column.lines', numeric: true, card: 'skip', cell: (row) => row.lineCount },
          { label: 'journal.column.employee', card: 'skip', cell: (row) => row.employeeName || missing },
        ]}
        rows={journal.rows}
        rowKey={(row) => row.id}
        state={{ of: (row) => row.status, legend: ['posted', 'draft'] }}
        selection={{ key: selected, onSelect: (row) => setSelected(row.id), onDrop: () => setSelected(null), onOpen: (row) => onOpen(row.id) }}
        loading={journal.loading}
        error={journal.error}
        cause={journal.cause}
        onRetry={journal.reload}
        pager={pagerOf(journal)}
        filtered={period.kind !== 'all' || status !== '' || warehouseId !== ''}
        onClear={() => {
          setPeriod(ALL_TIME)
          setStatus('')
          setWarehouseId('')
        }}
      />
      {sheet && <CountSheetDialog warehouse={filtered} onClose={() => setSheet(false)} />}
    </>
  )
}
