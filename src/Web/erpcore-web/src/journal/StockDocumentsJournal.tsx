import { useState } from 'react'
import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { draftsWithin, keepsDrafts, listStockDocuments, listStockDrafts, type DocumentKind, type StockDocumentRow, type StockDraftRow } from '../inventory/api'
import { rowMarks } from '../inventory/transit'
import { usePhone } from '../components/usePhone'
import { TransitMarks } from '../inventory/TransitMark'
import { useWarehouses } from '../inventory/useWarehouses'
import { CommentText } from './CommentText'
import { PeriodPopover, STATUS_OPTIONS, StatusSelect, WarehouseSelect } from './JournalFilters'
import type { JournalActions } from './JournalToolbar'
import { JournalView, type JournalColumn } from './JournalView'
import { linkedPeriod, type ListLink } from './listLink'
import { PageTotals } from './PageTotals'
import { ALL_TIME, type PeriodChoice } from './period'
import { pagerOf, seenCount, useJournal } from './useJournal'
import { StatusMark, type RowState } from './StatusMark'
import { ZeroCostNote } from './ZeroCostNote'
import { useVatPayerToday } from '../sales/useVatPayerToday'
import { usePeriodRange } from '../today'

const TITLES: Record<DocumentKind, MessageKey> = {
  receipt: 'nav.item.goodsReceipt',
  issue: 'nav.item.goodsIssue',
  transfer: 'nav.item.transfer',
  opening: 'nav.item.openingStock',
}

/** A document, or a saved draft of one: the draft has no number, and its date is that of the last save. */
type Row = StockDocumentRow & { draft?: StockDraftRow }

const draftRow = (draft: StockDraftRow): Row => ({
  id: draft.id,
  kind: draft.kind,
  number: null,
  documentDate: draft.savedOn,
  status: 'draft',
  warehouseId: draft.warehouseId,
  targetWarehouseId: draft.targetWarehouseId,
  comment: null,
  lineCount: draft.lineCount,
  hasZeroCost: false,
  supplierName: draft.supplierName,
  employeeName: draft.employeeName,
  totalCost: draft.totalCost ?? undefined,
  draft,
})

/**
 * The journal of one kind of stock document. The drafts of a receipt and a transfer stand above the posted ones, on the first page
 * (ERPCO-832). It offers only new and open; a draft is changed, posted and marked in its own window (GH #883, #772).
 */
export function StockDocumentsJournal({
  kind,
  onOpen,
  onCreate,
  onImport,
  initial,
}: {
  kind: DocumentKind
  onOpen: (id: string, draft: boolean) => void
  /** Left out for a member who only reads: the list then has no way to make a document. */
  onCreate?: () => void
  /** Opening stock only: the documents made from a file. */
  onImport?: () => void
  /** The month end page's link: its drafts, up to the month's last day. */
  initial?: ListLink
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const warehouses = useWarehouses()
  const [period, setPeriod] = useState<PeriodChoice>(() => linkedPeriod(initial) ?? ALL_TIME)
  const [status, setStatus] = useState<'' | 'draft' | 'posted' | 'marked'>(initial?.drafts ? 'draft' : '')
  const [warehouseId, setWarehouseId] = useState('')
  const [selected, setSelected] = useState<string | null>(null)
  const range = usePeriodRange(period)
  const paysVat = useVatPayerToday(kind === 'receipt') !== false

  const journal = useJournal<Row>(
    JSON.stringify([kind, range, warehouseId, status]),
    async (cursor, signal) => {
      // Asked for drafts, the list is them alone, the period taken on the day of the last save, the only date a draft has.
      if (keepsDrafts(kind) && (status === 'draft' || status === 'marked')) {
        const drafts = draftsWithin(await listStockDrafts(kind, warehouseId, signal), status === 'marked', range.from, range.to)
        return { rows: drafts.map(draftRow), next: null }
      }
      // Otherwise the period is of posted documents: hiding a draft by it would let the draft be forgotten.
      const [page, drafts] = await Promise.all([
        listStockDocuments(kind, range, warehouseId, cursor, signal),
        cursor === null && status === '' && keepsDrafts(kind) ? listStockDrafts(kind, warehouseId, signal) : [],
      ])
      return { ...page, rows: [...drafts.map(draftRow), ...page.rows] }
    },
    'journal.forbidden',
  )

  const missing = intl.formatMessage(message('sales.missing'))
  const noNumber = intl.formatMessage(message('stockDraft.noNumber'))
  const phone = usePhone()
  const open = (row: Row) => onOpen(row.id, row.draft !== undefined)
  const stateOf = (row: Row): RowState => (row.cancelledAt ? 'cancelled' : row.draft?.deletionMarked ? 'marked' : row.status)
  const warehouseName = (id: string | null) => warehouses.find((warehouse) => warehouse.id === id)?.name ?? missing
  const current = journal.rows.find((row) => row.id === selected)
  const actions: JournalActions = {
    ...(onCreate && { create: { kind: 'live' as const, onClick: onCreate } }),
    ...(onImport && { importFile: { kind: 'live' as const, onClick: onImport } }),
    open: current
      ? { kind: 'live', onClick: () => open(current) }
      : { kind: 'off', reason: intl.formatMessage(message('journal.reason.select')) },
  }

  // Only where goods are received by the other side (decision 55): elsewhere every transfer is simply posted.
  const transit = journal.rows.some((row) => row.transitState)
  // The server leaves the sums out for a user who may not see costs: then there is no column and no total.
  const priced = kind === 'receipt' && journal.rows.some((row) => row.totalCost)
  // A phone card has no column heading, so the card and the page total say it beside the sum.
  const withoutVat = priced && paysVat && <span className="muted">{intl.formatMessage(message('dashboard.withoutVat'))}</span>
  // A receipt's card reads number, supplier, then date and warehouse on one line.
  const receiptCard = phone && kind === 'receipt'
  const supplier = { label: 'form.field.supplier' as const, cell: (row: Row) => row.supplierName || missing }
  const columns: JournalColumn<Row>[] = [
    {
      label: 'journal.column.number',
      // Its own button, so the cost note stays outside the button's name.
      own: true,
      cell: (row) => (
        <>
          <button
            type="button"
            className="journal-number plain"
            aria-label={row.draft ? noNumber : undefined}
            onClick={(event) => {
              event.stopPropagation()
              setSelected(row.id)
              open(row)
            }}
          >
            {row.number ?? (row.draft && phone ? noNumber : missing)}
          </button>
          {row.draft?.old && (
            <span className="cell-note">{intl.formatMessage(message('stockDraft.age'), { n: row.draft.ageDays })}</span>
          )}
          {row.hasZeroCost && <ZeroCostNote />}
        </>
      ),
    },
    ...(receiptCard
      ? [
          supplier,
          {
            label: 'journal.column.date' as const,
            card: 'line' as const,
            cell: (row: Row) => (
              <>
                <span>{`${formatDate(row.documentDate, format)} · ${warehouseName(row.warehouseId)}`}</span>
                {row.totalCost && withoutVat}
              </>
            ),
          },
        ]
      : [{ label: 'journal.column.date' as const, cell: (row: Row) => formatDate(row.documentDate, format) }]),
    ...(transit ? [{ label: 'journal.column.status' as const, cell: (row: Row) => (row.draft ? <StatusMark state={stateOf(row)} /> : <TransitMarks marks={rowMarks(row)} />) }] : []),
    ...(kind === 'transfer'
      ? [
          { label: 'posting.from' as const, cell: (row: Row) => warehouseName(row.warehouseId) },
          { label: 'posting.to' as const, cell: (row: Row) => warehouseName(row.targetWarehouseId) },
        ]
      : receiptCard
        ? []
        : [{ label: 'journal.column.warehouse' as const, cell: (row: Row) => warehouseName(row.warehouseId) }]),
    ...(kind === 'receipt' && !receiptCard ? [supplier] : []),
    ...(priced
      ? [
          {
            // "Without VAT" is a payer's word (decision 195).
            label: paysVat ? ('journal.column.amountNet' as const) : ('journal.column.amount' as const),
            numeric: true,
            cell: (row: Row) => (row.totalCost ? <MoneyText {...row.totalCost} /> : missing),
            // A cancelled receipt left the stock again and a draft never came into it, so the total counts neither.
            total: (shown: ReadonlyArray<Row>) => (
              <>
                <PageTotals items={shown.flatMap((row) => (row.totalCost && !row.cancelledAt && !row.draft ? [row.totalCost] : []))} />
                {receiptCard && withoutVat}
              </>
            ),
          },
        ]
      : []),
    // A phone card leaves the line count out: alone it is a number with no name (GH #1005).
    { label: 'journal.column.lines', numeric: true, card: 'skip', cell: (row) => row.lineCount },
    { label: 'journal.column.employee', card: 'skip', cell: (row) => row.employeeName || missing },
    // Opening stock takes no comment.
    ...(kind === 'opening'
      ? []
      : [
          {
            label: 'journal.column.comment' as const,
            cell: (row: Row) => (row.comment ? <CommentText text={row.comment} /> : missing),
          },
        ]),
  ]

  return (
    <JournalView
      title={TITLES[kind]}
      count="journal.count.documents"
      seen={seenCount(journal)}
      actions={actions}
      selected={current && (current.number ?? (current.draft ? noNumber : null) ?? `${formatDate(current.documentDate, format)} · ${warehouseName(current.warehouseId)}`)}
      filters={
        <>
          <PeriodPopover value={period} onChange={setPeriod} />
          {keepsDrafts(kind) && <StatusSelect value={status} options={STATUS_OPTIONS.documents} onChange={setStatus} />}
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
              of: stateOf,
              legend: [
                'posted',
                ...(keepsDrafts(kind) ? ['draft' as const] : []),
                ...(journal.rows.some((row) => stateOf(row) === 'marked') ? ['marked' as const] : []),
                ...(kind === 'opening' || kind === 'receipt' ? ['cancelled' as const] : []),
              ],
            }
      }
      empty={kind === 'opening' ? { none: 'openingStock.empty', filtered: 'journal.empty.rowsFiltered' } : undefined}
      selection={{ key: selected, onSelect: (row) => setSelected(row.id), onDrop: () => setSelected(null), onOpen: open }}
      loading={journal.loading}
      error={journal.error}
      cause={journal.cause}
      onRetry={journal.reload}
      pager={pagerOf(journal)}
      filtered={period.kind !== 'all' || warehouseId !== '' || status !== ''}
      onClear={() => {
        setPeriod(ALL_TIME)
        setWarehouseId('')
        setStatus('')
      }}
      hint="journal.hint.open"
    />
  )
}
