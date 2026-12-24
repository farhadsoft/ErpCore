import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { ProductName } from '../catalog/ProductName'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatDateTime, formatQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { useRecordSummaries } from '../metadata/useRecordNames'
import { quantityText } from '../reporting/quantityText'
import { listWarehouses, type WarehouseName } from '../sales/api'
import { ColumnChooser } from './ColumnChooser'
import { ORDER_COLUMNS, useHiddenColumns, type ColumnId } from './columns'
import { CommentText } from './CommentText'
import { PAGE_SIZE, listMovements, listOrders, listPayments, type Movement, type Payment, type SalesOrder } from './api'
import {
  CustomerFilter,
  PeriodPopover,
  STATUS_OPTIONS,
  SearchField,
  StatusSelect,
  WarehouseSelect,
} from './JournalFilters'
import type { JournalAction, JournalActions } from './JournalToolbar'
import { JournalView } from './JournalView'
import { ALL_TIME, type PeriodChoice } from './period'
import { ListExportLinks } from '../components/ListExportLinks'
import { LIST_EXPORTS } from '../reporting/api'
import { useInvoiceRefs } from './useInvoiceRefs'
import { MarkConfirm } from './MarkConfirm'
import { PageTotals } from './PageTotals'
import { pagerOf, seenCount, useDebounced, useJournal, useReason } from './useJournal'
import { useMemberNames } from './useMemberNames'
import { markOrder } from '../sales/orders'
import { useWindowState } from '../components/windowContext'
import { usePeriodRange } from '../today'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'

/*
 * The journals of dated rows: customer orders, payment receipts and stock movements, each on the endpoint that already
 * exists. A column the endpoint has no data for is left out rather than shown empty.
 */

type OrdersProps = {
  /** Opens the order form; without it the rows only read. */
  onOpen?: (order: SalesOrder) => void
  onCreate?: () => void
  /** Whose column choice to remember in this browser. */
  userId?: string
}

export function OrdersJournal({ onOpen, onCreate, userId }: OrdersProps = {}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const missing = intl.formatMessage(message('sales.missing'))
  const [period, setPeriod] = useState<PeriodChoice>(ALL_TIME)
  const [text, setText] = useState('')
  const [customer, setCustomer] = useState({ id: '', label: '' })
  const [status, setStatus] = useState<'draft' | 'invoiced' | 'marked' | ''>('')
  const range = usePeriodRange(period)
  const needle = useDebounced(text).trim()
  const filter = { q: needle, customerId: customer.id, status }
  const journal = useJournal<SalesOrder>(
    JSON.stringify([range, filter]),
    (cursor, signal) => listOrders(range, filter, cursor, signal),
    'journal.forbidden',
  )

  const reason = useReason('journal.forbidden')
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [actionError, setActionError] = useState<string | null>(null)
  const [marking, setMarking] = useState(false)
  // The order the deletion question is about.
  const [asking, setAsking] = useState<SalesOrder | null>(null)
  const [hidden, toggleColumn] = useHiddenColumns('order', userId, ORDER_COLUMNS)
  const members = useMemberNames(!hidden.has('responsible'))
  const selected = journal.rows.find((order) => order.id === selectedId) ?? null

  async function mark(order: SalesOrder) {
    setActionError(null)
    setMarking(true)
    try {
      await markOrder(order.id, !order.markedForDeletion)
      journal.reload()
    } catch (cause) {
      setActionError(intl.formatMessage(message('journal.mark.failed'), { reason: reason(cause) }))
    } finally {
      setMarking(false)
    }
  }

  const off = (key: MessageKey): JournalAction => ({ kind: 'off', reason: intl.formatMessage(message(key)) })
  const actions: JournalActions = onOpen
    ? {
        create: onCreate && { kind: 'live', onClick: onCreate },
        markDeleted: !selected
          ? off('journal.reason.select')
          : selected.status !== 'draft'
            ? off('journal.reason.onlyDraft')
            : {
                kind: 'live',
                label: selected.markedForDeletion ? 'journal.action.unmark' : undefined,
                onClick: () => (selected.markedForDeletion ? void mark(selected) : setAsking(selected)),
                busy: marking,
              },
      }
    : {}
  const filtered = range.from !== null || range.to !== null || needle !== '' || customer.id !== '' || status !== ''
  const named = (order: SalesOrder) => `${formatDate(order.orderDate, format)} · ${order.customerName || missing}`
  const stateOf = (order: SalesOrder) =>
    order.status === 'invoiced' ? 'invoiced' : order.markedForDeletion ? 'marked' : 'draft'

  function clear() {
    setPeriod(ALL_TIME)
    setText('')
    setCustomer({ id: '', label: '' })
    setStatus('')
  }

  function orderCell(id: ColumnId, order: SalesOrder) {
    switch (id) {
      case 'customer':
        return order.customerName || missing
      case 'lines':
        return order.lines.length
      case 'comment':
        return order.comment ? <CommentText text={order.comment} /> : missing
      case 'responsible':
        return (order.createdBy && members.get(order.createdBy)) || missing
      default:
        return null
    }
  }

  return (
    <>
      <JournalView
        title="nav.item.customerOrders"
        count="journal.count.documents"
        seen={seenCount(journal)}
        actions={actions}
        selected={selected && named(selected)}
        actionError={actionError}
        selection={onOpen && { key: selectedId, onSelect: (order) => setSelectedId(order.id), onOpen }}
        filters={
          <>
            <PeriodPopover value={period} onChange={setPeriod} />
            <CustomerFilter value={customer.id} label={customer.label} onChange={(id, label) => setCustomer({ id, label })} />
            <StatusSelect value={status} options={STATUS_OPTIONS.orders} onChange={setStatus} />
            <SearchField value={text} onChange={setText} />
          </>
        }
        exports={
          <ListExportLinks
            list={LIST_EXPORTS.orders}
            filters={{ from: range.from, to: range.to, q: needle, customerId: customer.id, status }}
          />
        }
        chooser={<ColumnChooser columns={ORDER_COLUMNS} hidden={hidden} onToggle={toggleColumn} />}
        columns={[
          { label: 'journal.column.date', cell: (order) => formatDate(order.orderDate, format) },
          // The state has its own first column.
          ...ORDER_COLUMNS.filter(([id]) => id !== 'status' && !hidden.has(id)).map(([id, label]) => ({
            label,
            numeric: id === 'lines',
            cell: (order: SalesOrder) => orderCell(id, order),
          })),
        ]}
        rows={journal.rows}
        rowKey={(order) => order.id}
        state={{ of: stateOf, legend: ['invoiced', 'draft', 'marked'], iconOnly: hidden.has('status') }}
        loading={journal.loading}
        error={journal.error}
        cause={journal.cause}
        onRetry={journal.reload}
        pager={pagerOf(journal)}
        filtered={filtered}
        onClear={clear}
      />
      {asking && (
        <MarkConfirm
          details={[
            [intl.formatMessage(message('confirm.detail.document')), intl.formatMessage(message('journal.column.order'))],
            [intl.formatMessage(message('confirm.detail.date')), formatDate(asking.orderDate, format)],
            [intl.formatMessage(message('form.field.customer')), asking.customerName],
          ]}
          onCancel={() => setAsking(null)}
          onConfirm={() => {
            setAsking(null)
            void mark(asking)
          }}
        />
      )}
    </>
  )
}

const METHODS: Record<Payment['method'], MessageKey> = {
  cash: 'journal.method.cash',
  bank: 'journal.method.bank',
}

export function PaymentsJournal() {
  const intl = useIntl()
  const { user } = useAuth()
  const format = useDisplayFormat()
  const missing = intl.formatMessage(message('sales.missing'))
  const [period, setPeriod] = useState<PeriodChoice>(ALL_TIME)
  // The endpoint answers every payment at once; the table (and the invoice look-ups behind it) shows 50 of them a page.
  const [page, setPage] = useState(0)
  const range = usePeriodRange(period)
  const journal = useJournal<Payment>(
    JSON.stringify(range),
    (_cursor, signal) => listPayments(range, signal),
    'journal.forbidden',
  )
  const offset = page * PAGE_SIZE
  const rows = journal.rows.slice(offset, offset + PAGE_SIZE)
  const invoices = useInvoiceRefs(rows.map((payment) => payment.invoiceId))

  function choosePeriod(value: PeriodChoice) {
    setPage(0)
    setPeriod(value)
  }

  return (
    <JournalView
      title="nav.item.paymentReceipts"
      count="journal.count.documents"
      // Every payment of the period is here, so the count is exact.
      seen={String(journal.rows.length)}
      actions={{}}
      // A payment is not created here: the line says where, to a member who may record one.
      why={can(user, 'payments.write') ? 'journal.why.payments' : undefined}
      filters={<PeriodPopover value={period} onChange={choosePeriod} />}
      exports={<ListExportLinks list={LIST_EXPORTS.payments} filters={{ from: range.from, to: range.to }} />}
      columns={[
        { label: 'journal.column.date', cell: (payment) => formatDate(payment.paymentDate, format) },
        { label: 'journal.column.invoice', cell: (payment) => invoices[payment.invoiceId]?.number ?? missing },
        { label: 'journal.column.customer', cell: (payment) => invoices[payment.invoiceId]?.customer ?? missing },
        { label: 'journal.column.method', cell: (payment) => intl.formatMessage(message(METHODS[payment.method])) },
        {
          label: 'journal.column.amount',
          numeric: true,
          cell: (payment) => <MoneyText amount={payment.amount} currency={payment.currency} />,
          total: (shown) => <PageTotals items={shown} />,
        },
      ]}
      rows={rows}
      rowKey={(payment) => payment.id}
      loading={journal.loading}
      error={journal.error}
      cause={journal.cause}
      onRetry={journal.reload}
      pager={
        journal.rows.length > PAGE_SIZE
          ? {
              range: `${offset + 1}–${offset + rows.length}`,
              hasPrev: page > 0,
              hasNext: offset + rows.length < journal.rows.length,
              onPrev: () => setPage(page - 1),
              onNext: () => setPage(page + 1),
            }
          : undefined
      }
      filtered={range.from !== null || range.to !== null}
      onClear={() => choosePeriod(ALL_TIME)}
    />
  )
}

const KINDS: Record<Movement['kind'], MessageKey> = {
  receipt: 'journal.movement.receipt',
  issue: 'journal.movement.issue',
  transfer: 'journal.movement.transfer',
  count_adjustment: 'journal.movement.countAdjustment',
  opening: 'journal.movement.opening',
  opening_cancel: 'journal.movement.openingCancel',
}

export function MovementsJournal() {
  const { visit } = useWindowState()
  const intl = useIntl()
  const format = useDisplayFormat()
  const missing = intl.formatMessage(message('sales.missing'))
  const [period, setPeriod] = useState<PeriodChoice>(ALL_TIME)
  const [warehouseId, setWarehouseId] = useState('')
  const [warehouses, setWarehouses] = useState<readonly WarehouseName[]>([])
  const range = usePeriodRange(period)
  const journal = useJournal<Movement>(
    JSON.stringify([range, warehouseId]),
    (cursor, signal) => listMovements(range, warehouseId, cursor, signal),
    'journal.forbidden',
  )
  const products = useRecordSummaries(
    'product',
    journal.rows.map((movement) => movement.productId),
  )

  useEffect(() => {
    const abort = new AbortController()
    listWarehouses(abort.signal).then(
      (list) => !abort.signal.aborted && setWarehouses(list),
      () => undefined, // without the list there is nothing to choose; the rows carry their own warehouse names
    )
    return () => abort.abort()
  }, [visit])

  function clear() {
    setPeriod(ALL_TIME)
    setWarehouseId('')
  }

  // The server leaves the costs out for a user it does not show them to.
  const withCost = journal.rows.some((movement) => movement.totalCost !== undefined)

  return (
    <JournalView
      title="nav.item.stockMovements"
      count="journal.count.rows"
      seen={seenCount(journal)}
      // Movements come from documents: the register has no action of its own, so an empty list says which make one.
      actions={{}}
      empty={{ none: 'journal.empty.rows', filtered: 'journal.empty.rowsFiltered', hint: 'journal.empty.movementsHint' }}
      filters={
        <>
          <PeriodPopover value={period} onChange={setPeriod} />
          <WarehouseSelect value={warehouseId} options={warehouses} onChange={setWarehouseId} />
        </>
      }
      exports={<ListExportLinks list={LIST_EXPORTS.movements} filters={{ from: range.from, to: range.to, warehouseId }} />}
      columns={[
        { label: 'journal.column.date', cell: (movement) => formatDate(movement.documentDate, format) },
        { label: 'journal.column.postedAt', cell: (movement) => formatDateTime(movement.occurredAt, format) },
        { label: 'journal.column.movement', cell: (movement) => intl.formatMessage(message(KINDS[movement.kind])) },
        { label: 'journal.column.product', cell: (movement) => <ProductName product={products[movement.productId]} /> },
        { label: 'journal.column.warehouse', cell: (movement) => movement.warehouseName || missing },
        {
          label: 'journal.column.quantity',
          numeric: true,
          cell: (movement) => quantityText(intl, format, movement.quantity, products[movement.productId]?.unit ?? null),
        },
        ...(withCost
          ? [
              {
                label: 'journal.column.unitCost' as const,
                numeric: true,
                cell: (movement: Movement) => (movement.unitCost ? formatQuantity(movement.unitCost, format) : missing),
              },
              {
                label: 'journal.column.totalCost' as const,
                numeric: true,
                cell: (movement: Movement) =>
                  movement.totalCost ? (
                    <MoneyText amount={movement.totalCost.amount} currency={movement.totalCost.currency} />
                  ) : (
                    missing
                  ),
              },
            ]
          : []),
      ]}
      rows={journal.rows}
      rowKey={(movement) => movement.id}
      loading={journal.loading}
      error={journal.error}
      cause={journal.cause}
      onRetry={journal.reload}
      pager={pagerOf(journal)}
      filtered={range.from !== null || range.to !== null || warehouseId !== ''}
      onClear={clear}
    />
  )
}
