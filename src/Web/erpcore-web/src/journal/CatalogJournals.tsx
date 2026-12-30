import { useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { PriceListDialog } from '../catalog/PriceListDialog'
import { useFailureText } from '../documents/useFailureText'
import { useRetailAdmin } from '../documents/useRetailAdmin'
import { useRetailBuyers } from '../documents/useRetailBuyers'
import { inlineRefusal } from '../i18n/useProblemTitle'
import { buyerOfShop, offerRetailBuyer } from '../sales/retail'
import { ListExportLinks } from '../components/ListExportLinks'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatPercent } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { unitName } from '../catalog/unitName'
import { LIST_EXPORTS, type ListExport } from '../reporting/api'
import { VAT_CATEGORY_LABELS, WAREHOUSE_KIND_LABELS, listAll, type PriceList, type Unit, type VatRate, type Warehouse } from './api'
import type { JournalActions } from './JournalToolbar'
import { JournalView, type JournalColumn, type JournalEmpty } from './JournalView'
import { seenCount, useJournal } from './useJournal'

/*
 * The catalog journals without a metadata entity (warehouses have a form): warehouses, units of measure, VAT rates and price lists. Each
 * endpoint answers its whole list, so there is no paging, and as in every catalog journal there is no period.
 */

type Props<Row> = {
  title: MessageKey
  url: string
  /** + Yarat, where the catalog has a form; a fixed list and one without a form have no button. */
  onCreate?: () => void
  columns: ReadonlyArray<JournalColumn<Row>>
  rowKey: (row: Row) => string
  inactive?: (row: Row) => boolean
  /** The records have a form: a row opens it. */
  onOpen?: (row: Row) => void
  /** The list's export route; the units have none. */
  exportList?: ListExport
  why?: MessageKey
  /** What an empty list says, in place of the common words; the note above the list then goes. */
  empty?: JournalEmpty
  notice?: ReactNode
  actionError?: string | null
}

function CatalogJournal<Row>({
  title,
  url,
  onCreate,
  columns,
  rowKey,
  inactive,
  onOpen,
  exportList,
  why,
  empty,
  notice,
  actionError,
}: Props<Row>) {
  const [selected, setSelected] = useState<string | null>(null)
  const journal = useJournal<Row>(url, (_cursor, signal) => listAll<Row>(url, signal), 'journal.forbidden')
  const actions: JournalActions = onCreate ? { create: { kind: 'live', onClick: onCreate } } : {}

  return (
    <JournalView<Row>
      title={title}
      count="journal.count.records"
      seen={seenCount(journal)}
      actions={actions}
      exports={exportList && <ListExportLinks list={exportList} />}
      why={empty && journal.rows.length === 0 ? undefined : why}
      empty={empty}
      notice={notice}
      actionError={actionError}
      columns={columns}
      rows={journal.rows}
      rowKey={rowKey}
      inactive={inactive}
      selection={onOpen && { key: selected, onSelect: (row) => setSelected(rowKey(row)), onDrop: () => setSelected(null), onOpen }}
      loading={journal.loading}
      error={journal.error}
      cause={journal.cause}
      onRetry={journal.reload}
    />
  )
}

const NO_SHOP: JournalEmpty = {
  none: 'warehouse.noShop',
  filtered: 'journal.empty.rowsFiltered',
  hint: 'warehouse.noShop.hint',
}

export function WarehousesJournal({
  onOpen,
  onCreate,
}: {
  onOpen: (warehouse: Warehouse) => void
  onCreate?: () => void
}) {
  const intl = useIntl()
  const reason = useFailureText()
  const { admin } = useRetailAdmin()
  const retail = useRetailBuyers()
  const [creating, setCreating] = useState<string | null>(null)
  const [made, setMade] = useState<string | null>(null)
  const [failed, setFailed] = useState<string | null>(null)

  /** Makes the warehouse a shop. */
  async function create(warehouse: Warehouse) {
    setCreating(warehouse.id)
    setMade(null)
    setFailed(null)
    try {
      await offerRetailBuyer(warehouse.id, true)
      const buyer = buyerOfShop(await retail.reload(), warehouse.id)
      if (buyer) setMade(intl.formatMessage(message('retail.admin.created'), { name: buyer.name }))
    } catch (cause) {
      setFailed(intl.formatMessage(message('warehouse.error'), { reason: inlineRefusal(reason(cause)) }))
    } finally {
      setCreating(null)
    }
  }

  const buyerColumn: JournalColumn<Warehouse> = {
    label: 'retail.admin.column',
    cell: (warehouse) => {
      const buyer = buyerOfShop(retail.buyers, warehouse.id)
      if (buyer) return buyer.name
      if (!warehouse.isActive) return intl.formatMessage(message('sales.missing'))
      return (
        <button
          type="button"
          className="journal-button"
          aria-label={intl.formatMessage(message('retail.admin.createFor'), { warehouse: warehouse.name })}
          disabled={creating !== null}
          // The row's own click opens the warehouse form; this one stays in the list.
          onClick={(event) => {
            event.stopPropagation()
            void create(warehouse)
          }}
          onDoubleClick={(event) => event.stopPropagation()}
        >
          {intl.formatMessage(message('retail.admin.create'))}
        </button>
      )
    },
  }

  return (
    <CatalogJournal<Warehouse>
      title="nav.item.warehouses"
      url="/api/inventory/warehouses"
      exportList={LIST_EXPORTS.warehouses}
      onCreate={onCreate}
      onOpen={onOpen}
      columns={[
        { label: 'journal.column.code', cell: (warehouse) => warehouse.code },
        {
          label: 'journal.column.name',
          cell: (warehouse) => (
            <>
              {warehouse.name}
              {!warehouse.isActive && <span className="tag">{intl.formatMessage(message('journal.notActive'))}</span>}
            </>
          ),
        },
        {
          label: 'journal.column.kind',
          cell: (warehouse) => intl.formatMessage(message(WAREHOUSE_KIND_LABELS[warehouse.kind ?? 'warehouse'])),
        },
        ...(admin ? [buyerColumn] : []),
      ]}
      why={admin ? 'retail.admin.shopsOnly' : undefined}
      // A company with no warehouse has no shop either; who cannot create one is not told to (ERPCO-937).
      empty={onCreate && NO_SHOP}
      notice={
        made && (
          <p role="status" className="muted">
            {made}
          </p>
        )
      }
      actionError={failed}
      rowKey={(warehouse) => warehouse.id}
      inactive={(warehouse) => !warehouse.isActive}
    />
  )
}

export function UnitsJournal() {
  const intl = useIntl()
  return (
    <CatalogJournal<Unit>
      title="nav.item.units"
      url="/api/catalog/units"
      why="journal.why.units"
      columns={[
        // The name alone: the UN/ECE code is the system's key, and only a unit with no name here is shown by it (GH #1005).
        { label: 'journal.column.name', cell: (unit) => unitName(intl, unit.code) },
      ]}
      rowKey={(unit) => unit.code}
    />
  )
}

export function VatRatesJournal() {
  const intl = useIntl()
  const format = useDisplayFormat()
  const missing = intl.formatMessage(message('sales.missing'))
  return (
    <CatalogJournal<VatRate>
      title="nav.item.vatRates"
      url="/api/catalog/vat-rates"
      exportList={LIST_EXPORTS.vatRates}
      columns={[
        // The country's own wording when the server has one, otherwise the code.
        {
          label: 'journal.column.name',
          cell: (rate) => (
            <>
              {rate.label || rate.code}
              {rate.isDefault && <span className="tag">{intl.formatMessage(message('journal.default'))}</span>}
            </>
          ),
        },
        { label: 'journal.column.percent', numeric: true, cell: (rate) => formatPercent(String(rate.percent), format) },
        { label: 'journal.column.category', cell: (rate) => intl.formatMessage(message(VAT_CATEGORY_LABELS[rate.category])) },
        { label: 'journal.column.validFrom', cell: (rate) => formatDate(rate.validFrom, format) },
        { label: 'journal.column.validTo', cell: (rate) => (rate.validTo ? formatDate(rate.validTo, format) : missing) },
        {
          label: 'journal.column.offered',
          cell: (rate) => intl.formatMessage(message(rate.isEnabled ? 'journal.yes' : 'journal.no')),
        },
      ]}
      rowKey={(rate) => rate.code}
    />
  )
}

/**
 * The company's price types. The server makes the standard ones and leaves the cost list out for a member who may not see cost (GH #775).
 * No row is marked as the default: a seller only picks a type, and which one comes first is not this screen's business.
 */
export function PriceListsJournal() {
  const mayCreate = can(useAuth().user, 'catalog.prices.post')
  const url = '/api/catalog/price-lists'
  const journal = useJournal<PriceList>(url, (_cursor, signal) => listAll<PriceList>(url, signal), 'journal.forbidden')
  const [adding, setAdding] = useState(false)
  // The window needs the lists, so the button is off until they are first read (GH #1583). Not on a later re-read: a button
  // switched off then would not take the focus back from the window that has just saved.
  const [read, setRead] = useState(false)
  if (!read && !journal.loading && !journal.error) setRead(true)

  function add() {
    if (journal.loading || journal.error) return
    setAdding(true)
  }

  return (
    <>
      <JournalView<PriceList>
        title="nav.item.priceLists"
        count="journal.count.records"
        seen={seenCount(journal)}
        actions={
          mayCreate
            ? { create: journal.error ? { kind: 'off', reason: journal.error } : { kind: 'live', onClick: add, busy: !read } }
            : {}
        }
        exports={<ListExportLinks list={LIST_EXPORTS.priceLists} />}
        columns={[
          { label: 'journal.column.name', cell: (list) => list.name },
          { label: 'journal.column.currency', cell: (list) => list.currency },
        ]}
        rows={journal.rows}
        rowKey={(list) => list.id}
        loading={journal.loading}
        error={journal.error}
        cause={journal.cause}
        onRetry={journal.reload}
      />
      {adding && (
        <PriceListDialog
          first={journal.rows.length === 0}
          hasDefault={journal.rows.some((list) => list.isDefault)}
          onClose={() => setAdding(false)}
          onSaved={() => {
            setAdding(false)
            journal.reload()
          }}
        />
      )}
    </>
  )
}
