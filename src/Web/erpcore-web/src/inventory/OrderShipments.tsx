import { useCallback, useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { unitName } from '../catalog/unitName'
import { FormButton, useDocumentKeys } from '../documents/DocumentChrome'
import { orderTitle } from '../documents/documentName'
import { foldSearch } from '../documents/foldSearch'
import { MarkIcon } from '../documents/PaymentState'
import { SendForOrderDialog } from '../documents/SendForOrderDialog'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatTrimmedQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { SearchField } from '../journal/JournalFilters'
import { JournalView, type JournalColumn } from '../journal/JournalView'
import { useRecordSummaries } from '../metadata/useRecordNames'
import { ActionKeys } from '../sales/actionKeys'
import { isPositive, listTransferable, rowKey, type TransferableOrder } from '../sales/orderSend'
import { SeriesText } from '../series/SeriesText'
import { StockDocumentView } from './StockDocumentView'
import { TransitMarks } from './TransitMark'
import { useInventoryFailure } from './useInventoryFailure'
import { useWarehouses } from './useWarehouses'

/**
 * "Send for orders": the warehouse's list of customer orders that wait for goods. It reads no price, customer or money: only the
 * shop, the order's number and date, and the goods.
 */
export function OrderShipments() {
  const intl = useIntl()
  const reason = useInventoryFailure()
  const [opened, setOpened] = useState<TransferableOrder | null>(null)
  const [sent, setSent] = useState<string | null>(null)
  const [attempt, setAttempt] = useState(0)
  const [answer, setAnswer] = useState<{ asked: number; orders: TransferableOrder[]; error?: { text: string; cause: unknown } } | null>(
    null,
  )
  const [shop, setShop] = useState('')
  const [search, setSearch] = useState('')
  const [selected, setSelected] = useState<string | null>(null)

  useEffect(() => {
    const abort = new AbortController()
    listTransferable(abort.signal).then(
      (orders) => !abort.signal.aborted && setAnswer({ asked: attempt, orders }),
      (cause: unknown) =>
        !abort.signal.aborted && setAnswer({ asked: attempt, orders: [], error: { text: reason(cause).text, cause } }),
    )
    return () => abort.abort()
    // The failure text reads the locale; a language change must not reload the list.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [attempt])

  const reload = () => setAttempt((previous) => previous + 1)
  const back = () => {
    setOpened(null)
    setSent(null)
    reload()
  }

  // The transfer just made, as the warehouse's other transfers are shown.
  if (sent) return <StockDocumentView kind="transfer" id={sent} onClose={back} />
  if (opened) return <OrderToSend key={opened.id} order={opened} onClose={back} onSent={setSent} />

  return (
    <ShipmentList
      orders={answer?.orders ?? []}
      loading={answer?.asked !== attempt}
      error={answer?.asked === attempt ? answer.error : undefined}
      title={intl.formatMessage(message('nav.item.orderShipments'))}
      shop={shop}
      search={search}
      selected={selected}
      onShop={setShop}
      onSearch={setSearch}
      onSelect={setSelected}
      onDrop={() => setSelected(null)}
      onOpen={(order) => {
        setSelected(order.id)
        setOpened(order)
      }}
      onRetry={reload}
    />
  )
}

type ListProps = {
  orders: readonly TransferableOrder[]
  loading: boolean
  error?: { text: string; cause: unknown }
  title: string
  shop: string
  search: string
  selected: string | null
  onShop: (shop: string) => void
  onSearch: (search: string) => void
  onSelect: (id: string) => void
  onDrop: () => void
  onOpen: (order: TransferableOrder) => void
  onRetry: () => void
}

function ShipmentList({ orders, loading, error, shop, search, selected, onShop, onSearch, onSelect, onDrop, onOpen, onRetry }: ListProps) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const warehouses = useWarehouses()
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const missing = t('sales.missing')
  const shopName = (id: string) => warehouses.find((warehouse) => warehouse.id === id)?.name ?? missing
  // The shops that wait for something, by name.
  const shops = [...new Set(orders.map((order) => order.warehouseId))]
    .map((id) => ({ id, name: shopName(id) }))
    .sort((a, b) => a.name.localeCompare(b.name))
  const wanted = foldSearch(search.trim())
  const rows = orders.filter(
    (order) =>
      (!shop || order.warehouseId === shop) &&
      (!wanted || [order.number, ...order.lines.map((line) => line.productName)].some((text) => text && foldSearch(text).includes(wanted))),
  )
  const current = rows.find((row) => row.id === selected)
  const open = useCallback(
    (id: string) => {
      const order = orders.find((row) => row.id === id)
      if (order) onOpen(order)
    },
    [orders, onOpen],
  )

  /** The first product and how many more the order waits for. */
  const goods = (order: TransferableOrder) => {
    const names = [...new Map(order.lines.map((line) => [line.productId, line.productName])).values()]
    const first = names[0] ?? missing
    return names.length > 1 ? `${first} +${names.length - 1}` : first
  }

  const columns: JournalColumn<TransferableOrder>[] = [
    { label: 'journal.column.number', card: 'title', cell: (row) => row.number ?? missing },
    { label: 'journal.column.date', card: 'aside', cell: (row) => formatDate(row.orderDate, format) },
    { label: 'order.send.shop', cell: (row) => shopName(row.warehouseId) },
    { label: 'order.send.goods', cell: goods },
    {
      label: 'order.moved.column',
      cell: (row) => {
        const part = row.lines.some((line) => isPositive(line.moved))
        return (
          <span className="list-mark">
            <MarkIcon mark={part ? 'partial' : 'unpaid'} />
            {t(part ? 'order.moved.part' : 'order.moved.none')}
          </span>
        )
      },
    },
    {
      label: 'order.send.col.transit',
      cell: (row) => (row.lines.some((line) => isPositive(line.inTransit)) ? <TransitMarks marks={['way']} /> : missing),
    },
  ]

  return (
    <JournalView
      title="nav.item.orderShipments"
      count="journal.count.documents"
      seen={String(rows.length)}
      actions={{
        open: current
          ? { kind: 'live', onClick: () => open(current.id) }
          : { kind: 'off', reason: t('journal.reason.select') },
      }}
      selected={current?.number ?? undefined}
      filters={
        <>
          <label>
            {t('order.send.shop')}
            <select value={shop} onChange={(event) => onShop(event.target.value)}>
              <option value="">{t('journal.filter.warehouseAll')}</option>
              {shops.map((option) => (
                <option key={option.id} value={option.id}>
                  {option.name}
                </option>
              ))}
            </select>
          </label>
          <SearchField value={search} onChange={onSearch} />
        </>
      }
      columns={columns}
      rows={rows}
      rowKey={(row) => row.id}
      empty={{ none: 'order.send.empty', filtered: 'journal.empty.rowsFiltered', hint: 'order.send.emptyHint' }}
      selection={{ key: selected, onSelect: (row) => onSelect(row.id), onDrop, onOpen: (row) => open(row.id) }}
      loading={loading}
      error={loading ? null : (error?.text ?? null)}
      cause={error?.cause}
      onRetry={onRetry}
      filtered={shop !== '' || search.trim() !== ''}
      onClear={() => {
        onShop('')
        onSearch('')
      }}
      hint="journal.hint.open"
    />
  )
}

/** One order as the warehouse sees it: its goods and how much of each has gone to the shop. */
function OrderToSend({
  order,
  onClose,
  onSent,
}: {
  order: TransferableOrder
  onClose: () => void
  onSent: (documentId: string) => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const section = useRef<HTMLElement>(null)
  const warehouses = useWarehouses()
  const [keys] = useState(() => new ActionKeys())
  const [lines, setLines] = useState(order.lines)
  const [sending, setSending] = useState(false)
  const products = useRecordSummaries(
    'product',
    lines.map((line) => line.productId),
  )
  useDocumentKeys(section, { close: onClose })

  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const missing = t('sales.missing')
  const figure = (quantity: string) => formatTrimmedQuantity(quantity, format)
  const title = orderTitle(intl, order, format)
  const open = lines.some((line) => isPositive(line.leftToSend))
  const fields: [MessageKey, string][] = [
    ['journal.column.date', formatDate(order.orderDate, format)],
    ['order.send.shop', warehouses.find((warehouse) => warehouse.id === order.warehouseId)?.name ?? missing],
  ]
  const columns: MessageKey[] = [
    'order.sell.col.ordered',
    'order.send.col.moved',
    'order.send.col.transit',
    'order.send.col.left',
  ]

  return (
    <section className="records document" ref={section}>
      <div className="document-heading">
        <div className="document-title">
          <h2>{title}</h2>
        </div>
      </div>
      <div className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
        {open && (
          <span className="document-primary">
            <FormButton primary text={t('order.send.send')} onClick={() => setSending(true)} />
          </span>
        )}
        <span className="journal-toolbar-end">
          <FormButton text={t('form.close')} shortcut="close" onClick={onClose} />
        </span>
      </div>
      <div className="document-fields">
        {fields.map(([label, value]) => (
          <label key={label}>
            {t(label)}
            <input type="text" readOnly value={value} />
          </label>
        ))}
      </div>
      <div className="line-panel">
        <table className="document-lines" data-cards>
          <thead>
            <tr>
              <th>{t('form.line.no')}</th>
              <th>{t('form.line.product')}</th>
              <th>{t('form.line.unit')}</th>
              {columns.map((column) => (
                <th key={column} className="amount">
                  {t(column)}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {lines.map((line, index) => {
              const unit = products[line.productId]?.unit
              const code = products[line.productId]?.code
              const figures = [line.quantity, line.moved, line.inTransit, line.leftToSend]
              return (
                <tr key={rowKey(line)}>
                  <td data-card="index">{index + 1}</td>
                  <td data-card="title" data-label={t('form.line.product')}>
                    {line.productName ?? products[line.productId]?.name ?? missing}
                    {code && <div className="muted">{code}</div>}
                    {line.characteristic && <SeriesText name={line.characteristic} />}
                  </td>
                  <td data-label={t('form.line.unit')}>{unit ? unitName(intl, unit) : missing}</td>
                  {figures.map((quantity, at) => (
                    <td key={columns[at]} className="amount" data-label={t(columns[at])}>
                      {figure(quantity)}
                    </td>
                  ))}
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>
      {sending && (
        <SendForOrderDialog
          order={order}
          rows={lines}
          keys={keys}
          reread={async () => {
            // An order with nothing left is no longer in the list.
            const now = (await listTransferable()).find((found) => found.id === order.id)
            const next = now?.lines ?? []
            setLines(next.length > 0 ? next : lines.map((line) => ({ ...line, leftToSend: '0' })))
            return next
          }}
          onSent={onSent}
          onClose={() => setSending(false)}
        />
      )}
    </section>
  )
}
