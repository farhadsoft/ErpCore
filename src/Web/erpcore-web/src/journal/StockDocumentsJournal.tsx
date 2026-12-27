import { useState } from 'react'
import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { listStockDocuments, type DocumentKind, type StockDocumentRow } from '../inventory/api'
import { rowMarks } from '../inventory/transit'
import { TransitMarks } from '../inventory/TransitMark'
import { useWarehouses } from '../inventory/useWarehouses'
import { CommentText } from './CommentText'
import { PeriodPopover, WarehouseSelect } from './JournalFilters'
import type { JournalActions } from './JournalToolbar'
import { JournalView, type JournalColumn } from './JournalView'
import { ALL_TIME, type PeriodChoice } from './period'
import { pagerOf, seenCount, useJournal } from './useJournal'
import { ZeroCostNote } from './ZeroCostNote'
import { usePeriodRange } from '../today'

const TITLES: Record<DocumentKind, MessageKey> = {
  receipt: 'nav.item.goodsReceipt',
  issue: 'nav.item.goodsIssue',
  transfer: 'nav.item.transfer',
  opening: 'nav.item.openingStock',
}

/**
 * The journal of one kind of stock document. A posted document cannot be changed and the server keeps no draft yet, so it offers
 * only new and open; the other actions of a document journal appear when they work (GH #883, #772).
 */
export function StockDocumentsJournal({
  kind,
  onOpen,
  onCreate,
  onImport,
}: {
  kind: DocumentKind
  onOpen: (id: string) => void
  onCreate: () => void
  /** Opening stock only: the documents made from a file. */
  onImport?: () => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const warehouses = useWarehouses()
  const [period, setPeriod] = useState<PeriodChoice>(ALL_TIME)
  const [warehouseId, setWarehouseId] = useState('')
  const [selected, setSelected] = useState<string | null>(null)
  const range = usePeriodRange(period)

  const journal = useJournal<StockDocumentRow>(
    JSON.stringify([kind, range, warehouseId]),
    (cursor, signal) => listStockDocuments(kind, range, warehouseId, cursor, signal),
    'journal.forbidden',
  )

  const missing = intl.formatMessage(message('sales.missing'))
  const warehouseName = (id: string | null) => warehouses.find((warehouse) => warehouse.id === id)?.name ?? missing
  const current = journal.rows.find((row) => row.id === selected)
  const actions: JournalActions = {
    create: { kind: 'live', onClick: onCreate },
    ...(onImport && { importFile: { kind: 'live' as const, onClick: onImport } }),
    open: current
      ? { kind: 'live', onClick: () => onOpen(current.id) }
      : { kind: 'off', reason: intl.formatMessage(message('journal.reason.select')) },
  }

  // Only where goods are received by the other side (decision 55): elsewhere every transfer is simply posted.
  const transit = journal.rows.some((row) => row.transitState)
  const columns: JournalColumn<StockDocumentRow>[] = [
    {
      label: 'journal.column.number',
      // Its own button, so the cost note stays outside the button's name.
      own: true,
      cell: (row) => (
        <>
          <button
            type="button"
            className="journal-number plain"
            onClick={(event) => {
              event.stopPropagation()
              setSelected(row.id)
              onOpen(row.id)
            }}
          >
            {row.number ?? missing}
          </button>
          {row.hasZeroCost && <ZeroCostNote />}
        </>
      ),
    },
    { label: 'journal.column.date', cell: (row) => formatDate(row.documentDate, format) },
    ...(transit ? [{ label: 'journal.column.status' as const, cell: (row: StockDocumentRow) => <TransitMarks marks={rowMarks(row)} /> }] : []),
    ...(kind === 'transfer'
      ? [
          { label: 'posting.from' as const, cell: (row: StockDocumentRow) => warehouseName(row.warehouseId) },
          { label: 'posting.to' as const, cell: (row: StockDocumentRow) => warehouseName(row.targetWarehouseId) },
        ]
      : [{ label: 'journal.column.warehouse' as const, cell: (row: StockDocumentRow) => warehouseName(row.warehouseId) }]),
    // A phone card leaves the line count out: alone it is a number with no name (GH #1005).
    { label: 'journal.column.lines', numeric: true, card: 'skip', cell: (row) => row.lineCount },
    { label: 'journal.column.employee', card: 'skip', cell: (row) => row.employeeName || missing },
    // Opening stock takes no comment.
    ...(kind === 'opening'
      ? []
      : [
          {
            label: 'journal.column.comment' as const,
            cell: (row: StockDocumentRow) => (row.comment ? <CommentText text={row.comment} /> : missing),
          },
        ]),
  ]

  return (
    <JournalView
      title={TITLES[kind]}
      count="journal.count.documents"
      seen={seenCount(journal)}
      actions={actions}
      selected={current && (current.number ?? `${formatDate(current.documentDate, format)} · ${warehouseName(current.warehouseId)}`)}
      filters={
        <>
          <PeriodPopover value={period} onChange={setPeriod} />
          <WarehouseSelect value={warehouseId} options={warehouses} onChange={setWarehouseId} />
        </>
      }
      columns={columns}
      rows={journal.rows}
      rowKey={(row) => row.id}
      // Where a transfer has its own marks, they say the state in place of "posted".
      state={
        transit
          ? undefined
          : {
              of: (row) => (row.cancelledAt ? 'cancelled' : row.status),
              legend: kind === 'opening' || kind === 'receipt' ? ['posted', 'cancelled'] : ['posted'],
            }
      }
      empty={kind === 'opening' ? { none: 'openingStock.empty', filtered: 'journal.empty.rowsFiltered' } : undefined}
      selection={{ key: selected, onSelect: (row) => setSelected(row.id), onOpen: (row) => onOpen(row.id) }}
      loading={journal.loading}
      error={journal.error}
      cause={journal.cause}
      onRetry={journal.reload}
      pager={pagerOf(journal)}
      filtered={period.kind !== 'all' || warehouseId !== ''}
      onClear={() => {
        setPeriod(ALL_TIME)
        setWarehouseId('')
      }}
      hint="journal.hint.open"
    />
  )
}
