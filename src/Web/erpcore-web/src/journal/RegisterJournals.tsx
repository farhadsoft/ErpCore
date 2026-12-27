import { useEffect, useId, useState } from 'react'
import { useIntl } from 'react-intl'
import { ProductName } from '../catalog/ProductName'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatDateTime, formatQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { referenceOf } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import { listMembers } from '../audit/api'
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
import { useMoneyDocuments } from './useMoneyDocuments'
import { MarkConfirm } from './MarkConfirm'
import { PAYMENT_METHODS } from './paymentText'
import { PageTotals } from './PageTotals'
import { pagerOf, seenCount, useDebounced, useJournal, useReason } from './useJournal'
import { useMemberNames } from './useMemberNames'
import { markOrder } from '../sales/orders'
import { orderName } from '../documents/documentName'
import { useWindowState } from '../components/windowContext'
import { OrderStateMark } from '../documents/OrderStateMark'
import { useBaseCurrency } from '../settings/useBaseCurrency'
import { usePeriodRange } from '../today'
import { useAuth } from '../auth/AuthProvider'
import { moveFocus } from '../components/arrowKeys'
import { DayTotal, type DayChoice } from './DayTotal'
import { HeldMoney } from './HeldMoney'
import { can, isLimited } from '../auth/session'
import { ActionKeys } from '../sales/actionKeys'
import { PaymentEntry } from './PaymentEntry'
import { ReverseDialog } from './ReverseDialog'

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
  const { user } = useAuth()
  const mayWrite = can(user, 'sales.write')
  // Without payments.read the server says nothing of what is paid, so there is no column for it.
  const mayReadMoney = can(user, 'payments.read')
  const columns = mayReadMoney ? ORDER_COLUMNS : ORDER_COLUMNS.filter(([id]) => id !== 'paid')
  const [hidden, toggleColumn] = useHiddenColumns('order', userId, ORDER_COLUMNS)
  const currency = useBaseCurrency(mayReadMoney && !hidden.has('paid'))
  const members = useMemberNames(!hidden.has('responsible'))
  const selected = journal.rows.find((order) => order.id === selectedId) ?? null

  async function mark(order: SalesOrder) {
    setActionError(null)
    setMarking(true)
    try {
      await markOrder(order.id, !order.markedForDeletion)
      journal.reload()
    } catch (cause) {
      // Refusing a mark, this code means a draft invoice; its plain sentence speaks of a sale that keeps an order from changing.
      const draft = !order.markedForDeletion && cause instanceof ProblemError && cause.code === 'sales.order_has_documents'
      const said = draft ? intl.formatMessage(message('order.mark.draft')) + referenceOf(cause) : reason(cause)
      setActionError(intl.formatMessage(message('journal.mark.failed'), { reason: said }))
    } finally {
      setMarking(false)
    }
  }

  const off = (key: MessageKey): JournalAction => ({ kind: 'off', reason: intl.formatMessage(message(key)) })
  const actions: JournalActions = onOpen
    ? {
        create: onCreate && { kind: 'live', onClick: onCreate },
        markDeleted: !mayWrite
          ? undefined
          : !selected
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
  const named = (order: SalesOrder) =>
    [order.number, formatDate(order.orderDate, format), order.customerName || missing].filter(Boolean).join(' · ')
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
        return order.customerName ? <span className="order-list-customer">{order.customerName}</span> : missing
      case 'lines':
        return order.lines.length
      case 'comment':
        return order.comment ? <CommentText text={order.comment} /> : missing
      case 'responsible': {
        const name = order.createdBy ? members.get(order.createdBy) : undefined
        return name ? <span className="order-list-member">{name}</span> : missing
      }
      case 'paid':
        return order.paid ? (
          <span className="order-paid-cell">
            <OrderStateMark of="paid" state={order.paid.state} short />
            {order.paid.state !== 'none' && (
              <span className="paid-figure">
                <MoneyText amount={order.paid.amount} currency={currency} />
              </span>
            )}
          </span>
        ) : (
          missing
        )
      case 'moved':
        // A phone card leaves out a cell that holds the dash alone; "Moved" says its dash there too.
        return order.moved ? <OrderStateMark of="moved" state={order.moved} short /> : <span>{missing}</span>
      case 'sold':
        return order.sold ? <OrderStateMark of="sold" state={order.sold} short /> : missing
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
        chooser={<ColumnChooser columns={columns} hidden={hidden} onToggle={toggleColumn} />}
        columns={[
          {
            label: 'journal.column.date',
            className: 'date',
            own: true,
            card: 'aside',
            cell: (order) => formatDate(order.orderDate, format),
          },
          {
            label: 'journal.column.number',
            card: 'title',
            cell: (order) =>
              onOpen ? (
                <button
                  type="button"
                  className="journal-number plain"
                  onClick={(event) => {
                    event.stopPropagation()
                    setSelectedId(order.id)
                    onOpen(order)
                  }}
                >
                  {order.number ?? missing}
                </button>
              ) : (
                (order.number ?? missing)
              ),
          },
          // The state has its own first column.
          ...columns.filter(([id]) => id !== 'status' && !hidden.has(id)).map(([id, label]) => ({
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
            [intl.formatMessage(message('confirm.detail.document')), orderName(intl, asking.number)],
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

/** Who recorded each row, by user id. Empty for a user who may not read the names; those rows then show the dash. */
function useRecorderNames(): ReadonlyMap<string, string> {
  const [names, setNames] = useState<ReadonlyMap<string, string>>(() => new Map())
  useEffect(() => {
    const abort = new AbortController()
    listMembers(abort.signal)
      .then((members) => !abort.signal.aborted && setNames(new Map(members.map((member) => [member.userId, member.email]))))
      .catch(() => undefined)
    return () => abort.abort()
  }, [])
  return names
}

const PAYMENT_TABS = [
  ['entries', 'dayTotal.tabEntries'],
  ['day', 'dayTotal.tab'],
  ['held', 'dayTotal.tabHeld'],
] as const

type PaymentsProps = {
  /** The signed-in user. */
  userId?: string
  openItem?: (sectionId: string, itemId: string, recordId?: string) => void
}

/** Money taken from buyers and given back to them: row by row, summed for one date, or still held on their orders. */
export function PaymentsJournal({ userId, openItem }: PaymentsProps = {}) {
  const intl = useIntl()
  const ids = useId()
  const [tab, setTab] = useState<(typeof PAYMENT_TABS)[number][0]>('entries')
  // The day total is refused to a member limited to some shops (GH #620).
  const { user } = useAuth()
  const limited = isLimited(user)
  const tabs = PAYMENT_TABS.filter(([id]) => id !== 'day' || !limited)
  // Kept here, so that a look at the entries does not lose the date and the till the day total was read for.
  const [day, setDay] = useState<DayChoice>({ date: '', warehouseId: '' })
  const [heldOn, setHeldOn] = useState('')
  const openOrder =
    openItem && can(user, 'sales.read') ? (id: string) => openItem('sales', 'sales.orders', id) : undefined
  const recorders = useRecorderNames()
  const title = intl.formatMessage(message('nav.item.paymentReceipts'))

  return (
    <section className="records journal payments-journal">
      <div className="journal-heading">
        <h2>{title}</h2>
      </div>
      <div role="tablist" className="document-tabs" aria-label={title} onKeyDown={(event) => moveFocus(event, 'horizontal')}>
        {tabs.map(([id, label]) => (
          <button
            key={id}
            type="button"
            role="tab"
            id={`${ids}tab-${id}`}
            aria-selected={tab === id}
            aria-controls={`${ids}panel`}
            tabIndex={tab === id ? 0 : -1}
            onClick={() => setTab(id)}
          >
            {intl.formatMessage(message(label))}
          </button>
        ))}
      </div>
      <div role="tabpanel" id={`${ids}panel`} aria-labelledby={`${ids}tab-${tab}`} className="journal-panel">
        {tab === 'entries' && <PaymentEntries userId={userId} recorders={recorders} />}
        {tab === 'day' && (
          <DayTotal userId={userId} recorders={recorders} choice={day} onChoose={setDay} onOpenOrder={openOrder} />
        )}
        {tab === 'held' && <HeldMoney date={heldOn} onChoose={setHeldOn} limited={limited} onOpenOrder={openOrder} />}
      </div>
    </section>
  )
}

function PaymentEntries({ userId, recorders }: { userId?: string; recorders: ReadonlyMap<string, string> }) {
  const intl = useIntl()
  const { user } = useAuth()
  const format = useDisplayFormat()
  const missing = intl.formatMessage(message('sales.missing'))
  const [period, setPeriod] = useState<PeriodChoice>(ALL_TIME)
  // The endpoint answers every payment at once; the table (and the look-ups behind it) shows 50 of them a page.
  const [page, setPage] = useState(0)
  const range = usePeriodRange(period)
  const journal = useJournal<Payment>(
    JSON.stringify(range),
    (_cursor, signal) => listPayments(range, signal),
    'journal.forbidden',
  )
  const offset = page * PAGE_SIZE
  const rows = journal.rows.slice(offset, offset + PAGE_SIZE)
  const documentOf = useMoneyDocuments(rows)
  const canReverse = can(user, 'payments.reverse')
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [reversing, setReversing] = useState<Payment | null>(null)
  const [keys] = useState(() => new ActionKeys())
  const [done, setDone] = useState(false)
  // The row an undo added: once the list has it, its page is shown.
  const [follow, setFollow] = useState<string | null>(null)
  const followed = follow ? journal.rows.findIndex((payment) => payment.id === follow) : -1
  if (followed >= 0) {
    setPage(Math.floor(followed / PAGE_SIZE))
    setFollow(null)
  }
  // Only a row on screen can be acted on.
  const selected = rows.find((payment) => payment.id === selectedId)
  const offReason: MessageKey | null = !selected
    ? 'journal.reason.select'
    : selected.reversesId
      ? 'refusal.payments.not_reversible'
      : selected.reversedById
        ? 'refusal.payments.already_reversed'
        : null

  function choosePeriod(value: PeriodChoice) {
    setPage(0)
    setFollow(null)
    setPeriod(value)
  }

  return (
    <>
      <JournalView
        embedded
        title="nav.item.paymentReceipts"
        count="journal.count.documents"
        // Every payment of the period is here, so the count is exact.
        seen={String(journal.rows.length)}
        actions={
          canReverse
            ? {
                reverse: offReason
                  ? { kind: 'off', reason: intl.formatMessage(message(offReason)) }
                  : {
                      kind: 'live',
                      onClick: () => {
                        setDone(false)
                        setReversing(selected!)
                      },
                    },
              }
            : {}
        }
        selected={selected ? documentOf(selected).number : null}
        selection={
          canReverse
            ? {
                key: selected?.id ?? null,
                onSelect: (payment) => {
                  if (payment.id === selectedId) return
                  setSelectedId(payment.id)
                  setDone(false)
                },
                // A payment has no screen of its own to open.
                onOpen: () => undefined,
              }
            : undefined
        }
        notice={
          done && (
            <p role="status" className="toast">
              {intl.formatMessage(message('journal.reverse.done'))}
            </p>
          )
        }
        // A payment is not created here: the line says where, to a member who may record one.
        why={can(user, 'payments.write') ? (canReverse ? 'journal.why.payments' : 'journal.why.payments.noReverse') : undefined}
        filters={<PeriodPopover value={period} onChange={choosePeriod} />}
        exports={<ListExportLinks list={LIST_EXPORTS.payments} filters={{ from: range.from, to: range.to }} />}
        columns={[
          // `own`: no button that would promise to open the row.
          { label: 'journal.column.date', own: true, cell: (payment) => formatDate(payment.paymentDate, format) },
          { label: 'journal.column.document', cell: (payment) => documentOf(payment).number ?? missing },
          { label: 'journal.column.customer', cell: (payment) => documentOf(payment).customer ?? missing },
          { label: 'journal.column.entry', cell: (payment) => <PaymentEntry payment={payment} /> },
          { label: 'journal.column.method', cell: (payment) => intl.formatMessage(message(PAYMENT_METHODS[payment.method])) },
          {
            label: 'journal.column.amount',
            numeric: true,
            cell: (payment) => <MoneyText amount={payment.amount} currency={payment.currency} />,
            total: (shown) => <PageTotals items={shown} />,
          },
          {
            label: 'journal.column.recordedBy',
            cell: (payment) =>
              !payment.createdBy
                ? missing
                : payment.createdBy === userId
                  ? intl.formatMessage(message('journal.recordedByYou'))
                  : (recorders.get(payment.createdBy) ?? missing),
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
      {reversing && (
        <ReverseDialog
          payment={reversing}
          document={documentOf(reversing).number ?? missing}
          keys={keys}
          onReversed={(undo) => {
            setReversing(null)
            setSelectedId(undo.id)
            setFollow(undo.id)
            setDone(true)
            journal.reload()
          }}
          onClose={(stale) => {
            setReversing(null)
            if (stale) journal.reload()
          }}
        />
      )}
    </>
  )
}

const KINDS: Record<Movement['kind'], MessageKey> = {
  receipt: 'journal.movement.receipt',
  issue: 'journal.movement.issue',
  transfer: 'journal.movement.transfer',
  count_adjustment: 'journal.movement.countAdjustment',
  opening: 'journal.movement.opening',
  opening_cancel: 'journal.movement.openingCancel',
  receipt_cancel: 'journal.movement.receiptCancel',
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
