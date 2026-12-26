import { useCallback, useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message } from '../i18n/locale'
import { WarehouseSelect } from '../journal/JournalFilters'
import { JournalView, type JournalColumn } from '../journal/JournalView'
import { totalsByUnit } from '../journal/decimal'
import { useRecordSummaries } from '../metadata/useRecordNames'
import { quantityText } from '../reporting/quantityText'
import { useCompanyToday } from '../today'
import type { StockDocumentRow } from './api'
import { StockDocumentView } from './StockDocumentView'
import { listOnTheWay, ON_THE_WAY_LIMIT, rowMarks, transitChanged } from './transit'
import { TransitMarks } from './TransitMark'
import { useInventoryFailure } from './useInventoryFailure'
import { useWarehouses } from './useWarehouses'

/** Whole days between two ISO dates, never below 0. */
const daysSince = (from: string, to: string) =>
  Math.max(0, Math.round((Date.parse(to.slice(0, 10)) - Date.parse(from.slice(0, 10))) / 86_400_000))

/** "Goods on the way" (decision 55): the transfers that are sent and not yet closed. */
export function GoodsOnTheWay() {
  const [viewing, setViewing] = useState<string | null>(null)
  if (viewing) return <StockDocumentView kind="transfer" id={viewing} onClose={() => setViewing(null)} />
  return <OnTheWayList onOpen={setViewing} />
}

function OnTheWayList({ onOpen }: { onOpen: (id: string) => void }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useInventoryFailure()
  const warehouses = useWarehouses()
  const today = useCompanyToday()
  const [warehouseId, setWarehouseId] = useState('')
  const [selected, setSelected] = useState<string | null>(null)
  const [attempt, setAttempt] = useState(0)
  const [answer, setAnswer] = useState<{ asked: string; rows: StockDocumentRow[]; error?: { text: string; cause: unknown } } | null>(null)
  const asked = `${attempt} ${warehouseId}`

  useEffect(() => {
    const abort = new AbortController()
    listOnTheWay(warehouseId, abort.signal).then(
      (rows) => {
        if (abort.signal.aborted) return
        setAnswer({ asked, rows })
        transitChanged()
      },
      (cause: unknown) => !abort.signal.aborted && setAnswer({ asked, rows: [], error: { text: reason(cause).text, cause } }),
    )
    return () => abort.abort()
    // The failure text reads the locale; a language change must not reload the list.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [asked])

  const loading = answer?.asked !== asked
  const rows = answer?.rows ?? []
  const products = useRecordSummaries(
    'product',
    rows.flatMap((row) => (row.open ?? []).map((line) => line.productId)),
  )
  const missing = intl.formatMessage(message('sales.missing'))
  const warehouseName = (id: string | null) => warehouses.find((warehouse) => warehouse.id === id)?.name ?? missing
  const current = rows.find((row) => row.id === selected)
  const open = useCallback(
    (id: string) => {
      setSelected(id)
      onOpen(id)
    },
    [onOpen],
  )

  /** One total per unit: two units are never added together. A product not read yet shows no figure rather than a wrong one. */
  const onTheWay = (row: StockDocumentRow) => {
    const lines = row.open ?? []
    // A product not read, or not readable, has no unit to total under.
    if (lines.some((line) => !products[line.productId]?.name)) return missing
    return totalsByUnit(lines.map((line) => ({ quantity: line.quantity, unit: products[line.productId]?.unit ?? '' })))
      .map(({ unit, total }) => quantityText(intl, format, total, unit || null))
      .join(' · ')
  }

  const age = (row: StockDocumentRow) => {
    // The company's today is read from the server; until it is here there is no age to say.
    if (!today) return missing
    const days = daysSince(row.documentDate, today)
    return days === 0 ? intl.formatMessage(message('transit.age.today')) : intl.formatMessage(message('transit.age.days'), { n: days })
  }

  const columns: JournalColumn<StockDocumentRow>[] = [
    { label: 'journal.column.status', own: true, cell: (row) => <TransitMarks marks={rowMarks(row)} /> },
    { label: 'journal.column.date', card: 'aside', cell: (row) => formatDate(row.documentDate, format) },
    {
      label: 'journal.column.number',
      card: 'title',
      cell: (row) => (
        <button
          type="button"
          className="journal-number plain"
          onClick={(event) => {
            event.stopPropagation()
            open(row.id)
          }}
        >
          {row.number ?? missing}
        </button>
      ),
    },
    { label: 'posting.from', cell: (row) => warehouseName(row.warehouseId) },
    { label: 'posting.to', cell: (row) => warehouseName(row.targetWarehouseId) },
    { label: 'transit.column.onTheWay', numeric: true, cell: onTheWay },
    { label: 'transit.column.age', cell: age },
  ]

  return (
    <JournalView
      title="nav.item.goodsOnTheWay"
      count="journal.count.documents"
      seen={rows.length >= ON_THE_WAY_LIMIT ? `${ON_THE_WAY_LIMIT}+` : String(rows.length)}
      actions={{
        open: current
          ? { kind: 'live', onClick: () => open(current.id) }
          : { kind: 'off', reason: intl.formatMessage(message('journal.reason.select')) },
      }}
      selected={current?.number}
      filters={<WarehouseSelect value={warehouseId} options={warehouses} onChange={setWarehouseId} />}
      columns={columns}
      rows={rows}
      rowKey={(row) => row.id}
      empty={{ none: 'transit.empty', filtered: 'transit.empty', hint: 'transit.empty.hint' }}
      selection={{ key: selected, onSelect: (row) => setSelected(row.id), onOpen: (row) => open(row.id) }}
      loading={loading}
      error={loading ? null : (answer?.error?.text ?? null)}
      cause={answer?.error?.cause}
      onRetry={() => setAttempt((previous) => previous + 1)}
      filtered={warehouseId !== ''}
      onClear={() => setWarehouseId('')}
      hint="journal.hint.open"
    />
  )
}
