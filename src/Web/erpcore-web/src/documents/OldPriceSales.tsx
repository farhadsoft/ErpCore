import { useEffect, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { unitName } from '../catalog/unitName'
import { useWindowState } from '../components/windowContext'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatMoney, formatTrimmedQuantity, trimZeros } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { PeriodPopover, WarehouseSelect } from '../journal/JournalFilters'
import { JournalView, type JournalColumn } from '../journal/JournalView'
import { ALL_TIME, type PeriodChoice } from '../journal/period'
import { pagerOf, seenCount, useJournal } from '../journal/useJournal'
import { useMemberNames } from '../journal/useMemberNames'
import { listWarehouses, type WarehouseName } from '../sales/api'
import { listOldPriceSales, type OldPriceSale } from '../sales/orders'
import { usePeriodRange } from '../today'
import { showTyped } from './draft'
import { InvoiceForm } from './InvoiceForm'
import { OrderForm } from './OrderForm'

const PAGE_SIZE = 50

type View = { mode: 'list' } | { mode: 'order'; id: string } | { mode: 'invoice'; id: string }
type Filters = { period: PeriodChoice; warehouseId: string }

const NO_FILTER: Filters = { period: ALL_TIME, warehouseId: '' }

/** Köhnə qiymətlə satışlar: what was sold at an order's older price, for whoever may override a price (decision 85). */
export function OldPriceSales({ openItem }: { openItem?: (sectionId: string, itemId: string, recordId?: string) => void }) {
  const [view, setView] = useState<View>({ mode: 'list' })
  const [filters, setFilters] = useState<Filters>(NO_FILTER)
  const list = () => setView({ mode: 'list' })

  if (view.mode === 'invoice') {
    return <InvoiceForm id={view.id} onClose={list} onOpenOrder={(id) => setView({ mode: 'order', id })} onOpenVatSettings={openItem && (() => openItem('settings', 'settings.company', 'tax'))} />
  }
  if (view.mode === 'order') return <OrderForm key={view.id} id={view.id} onClose={list} onOpenInvoice={(id) => setView({ mode: 'invoice', id })} />
  return <OldPriceList filters={filters} onFilter={setFilters} onOpen={setView} />
}

function OldPriceList({ filters, onFilter, onOpen }: { filters: Filters; onFilter: (filters: Filters) => void; onOpen: (view: View) => void }) {
  const intl = useIntl()
  const { user } = useAuth()
  const { visit } = useWindowState()
  const format = useDisplayFormat()
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const missing = t('sales.missing')
  const range = usePeriodRange(filters.period)
  const [warehouses, setWarehouses] = useState<readonly WarehouseName[]>([])
  const journal = useJournal<OldPriceSale>(
    JSON.stringify([range, filters.warehouseId]),
    async (cursor, signal) => {
      const rows = await listOldPriceSales({ ...range, warehouseId: filters.warehouseId, limit: PAGE_SIZE, cursor }, signal)
      return { rows, next: rows.length === PAGE_SIZE ? rows[rows.length - 1].id : null }
    },
    'journal.forbidden',
  )
  const members = useMemberNames(can(user, 'identity.members.read'))

  useEffect(() => {
    const abort = new AbortController()
    listWarehouses(abort.signal).then(
      (answer) => !abort.signal.aborted && setWarehouses(answer),
      () => undefined, // without the list there is nothing to choose, and the warehouse column shows the dash
    )
    return () => abort.abort()
  }, [visit])

  /** Money with every decimal the price has: a price is never rounded to be shown. */
  const priced = (wire: string, currency: string) => {
    const value = trimZeros(wire)
    const { decimals } = format.money
    const rounds = decimals !== 'auto' && (value.split('.')[1]?.length ?? 0) > decimals
    return rounds ? showTyped(value, format) : formatMoney(value, currency, format)
  }
  const link = (label: string, view: View): ReactNode =>
    can(user, 'sales.read') ? (
      <button type="button" className="journal-number" onClick={() => onOpen(view)}>
        {label}
      </button>
    ) : (
      label
    )
  // An email address is one long word: it is capped, so the product keeps its room.
  const member = (id: string | null) => {
    const name = id ? members.get(id) : undefined
    return name ? <span className="old-price-member">{name}</span> : missing
  }

  const columns: JournalColumn<OldPriceSale>[] = [
    { label: 'journal.column.date', card: 'title', className: 'date', cell: (row) => formatDate(row.date, format) },
    { label: 'oldPrice.col.invoice', cell: (row) => link(row.invoiceNumber ?? missing, { mode: 'invoice', id: row.invoiceId }) },
    { label: 'oldPrice.col.order', cell: (row) => link(row.orderNumber, { mode: 'order', id: row.orderId }) },
    { label: 'journal.column.warehouse', cell: (row) => warehouses.find((warehouse) => warehouse.id === row.warehouseId)?.name ?? missing },
    { label: 'form.line.product', cell: (row) => <span className="old-price-product">{row.productName}</span> },
    { label: 'form.line.quantity', numeric: true, cell: (row) => `${formatTrimmedQuantity(row.quantity, format)} ${unitName(intl, row.unitCode)}` },
    { label: 'form.line.price', numeric: true, cell: (row) => priced(row.unitPrice, row.currency) },
    { label: 'form.line.discount', numeric: true, cell: (row) => formatTrimmedQuantity(row.discountPercent, format) },
    {
      label: 'oldPrice.col.lowest',
      numeric: true,
      cell: (row) =>
        row.lowestPrice === null ? <span className="old-price-none">{t('oldPrice.noPrice')}</span> : priced(row.lowestPrice, row.currency),
    },
    // The server sends no money to a member who may not read it, so there is no column to show it in.
    ...(can(user, 'payments.read')
      ? [
          {
            label: 'oldPrice.col.advance' as const,
            numeric: true,
            cell: (row: OldPriceSale) => (row.deposit === null ? missing : <MoneyText amount={row.deposit} currency={row.currency} />),
          },
        ]
      : []),
    { label: 'oldPrice.col.created', cell: (row) => member(row.createdBy) },
    { label: 'oldPrice.col.posted', cell: (row) => member(row.postedBy) },
  ]

  return (
    <section className="records journal">
      <div className="journal-heading">
        <h2>{t('nav.item.oldPriceSales')}</h2>
      </div>
      <p className="muted">{t('oldPrice.hint')}</p>
      <JournalView<OldPriceSale>
        embedded
        title="nav.item.oldPriceSales"
        count="journal.count.rows"
        seen={seenCount(journal)}
        actions={{}}
        filters={
          <>
            <PeriodPopover value={filters.period} onChange={(period) => onFilter({ ...filters, period })} />
            <WarehouseSelect value={filters.warehouseId} options={warehouses} onChange={(warehouseId) => onFilter({ ...filters, warehouseId })} />
          </>
        }
        columns={columns}
        rows={journal.rows}
        rowKey={(row) => row.id}
        loading={journal.loading}
        error={journal.error}
        cause={journal.cause}
        onRetry={journal.reload}
        pager={pagerOf(journal)}
        filtered={filters.period.kind !== 'all' || filters.warehouseId !== ''}
        onClear={() => onFilter(NO_FILTER)}
        empty={{ none: 'oldPrice.empty', filtered: 'oldPrice.empty' }}
      />
    </section>
  )
}
