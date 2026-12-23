import { useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { PriceListDialog } from '../catalog/PriceListDialog'
import { createStandardPriceLists, missingStandardLists } from '../catalog/prices'
import { ListExportLinks } from '../components/ListExportLinks'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatPercent } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { unitName } from '../catalog/unitName'
import { useRecordRefusal } from '../metadata/useRecordRefusal'
import { LIST_EXPORTS, type ListExport } from '../reporting/api'
import { VAT_CATEGORY_LABELS, listAll, type PriceList, type Unit, type VatRate, type Warehouse } from './api'
import type { JournalActions } from './JournalToolbar'
import { JournalView, type JournalColumn } from './JournalView'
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
}

function CatalogJournal<Row>({ title, url, onCreate, columns, rowKey, inactive, onOpen, exportList }: Props<Row>) {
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
      columns={columns}
      rows={journal.rows}
      rowKey={rowKey}
      inactive={inactive}
      selection={onOpen && { key: selected, onSelect: (row) => setSelected(rowKey(row)), onOpen }}
      loading={journal.loading}
      error={journal.error}
      cause={journal.cause}
      onRetry={journal.reload}
    />
  )
}

export function WarehousesJournal({
  onOpen,
  onCreate,
}: {
  onOpen: (warehouse: Warehouse) => void
  onCreate?: () => void
}) {
  const intl = useIntl()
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
      ]}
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

/** A first-time company has no list and so no price on screen: the empty journal creates the standard ones in one click (GH #775). */
export function PriceListsJournal() {
  const intl = useIntl()
  const refusal = useRecordRefusal()
  const canWrite = can(useAuth().user, 'catalog.write')
  const url = '/api/catalog/price-lists'
  const journal = useJournal<PriceList>(url, (_cursor, signal) => listAll<PriceList>(url, signal), 'journal.forbidden')
  const [adding, setAdding] = useState(false)
  const [busy, setBusy] = useState(false)
  const [failure, setFailure] = useState<{ cause: unknown } | null>(null)

  const known = !journal.loading && !journal.error
  const missing = canWrite && known ? missingStandardLists(journal.rows) : []

  function add() {
    if (!known) return
    setFailure(null)
    setAdding(true)
  }

  async function createStandard() {
    setBusy(true)
    setFailure(null)
    try {
      await createStandardPriceLists()
    } catch (cause) {
      setFailure({ cause })
    } finally {
      setBusy(false)
      journal.reload()
    }
  }

  const standard = missing.length > 0 && (
    <div className="journal-offer">
      <button type="button" className="journal-button primary" disabled={busy} onClick={() => void createStandard()}>
        {intl.formatMessage(message('priceList.standard.create'))}
      </button>
      <span className="muted">
        {intl.formatMessage(message('priceList.standard.willCreate'), { names: missing.join(', ') })}
      </span>
    </div>
  )
  const empty = journal.rows.length === 0

  return (
    <>
      <JournalView<PriceList>
        title="nav.item.priceLists"
        count="journal.count.records"
        seen={seenCount(journal)}
        actions={canWrite ? { create: { kind: 'live', onClick: add, busy } } : {}}
        exports={<ListExportLinks list={LIST_EXPORTS.priceLists} />}
        columns={[
          {
            label: 'journal.column.name',
            cell: (list) => (
              <>
                {list.name}
                {list.isDefault && <span className="tag">{intl.formatMessage(message('journal.default'))}</span>}
              </>
            ),
          },
          { label: 'journal.column.currency', cell: (list) => list.currency },
        ]}
        rows={journal.rows}
        rowKey={(list) => list.id}
        notice={!empty && standard}
        emptyAction={empty && standard ? standard : undefined}
        actionError={failure && refusal.text(failure.cause)}
        loading={journal.loading}
        error={journal.error}
        cause={journal.cause}
        onRetry={journal.reload}
      />
      {adding && (
        <PriceListDialog
          first={empty}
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
