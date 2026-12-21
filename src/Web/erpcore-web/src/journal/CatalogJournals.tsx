import { useState } from 'react'
import { useIntl } from 'react-intl'
import { ListExportLinks } from '../components/ListExportLinks'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatPercent } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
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
  onCreate: () => void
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

/** The names of the units the server offers (UN/ECE Recommendation 20 codes); an unknown code shows without a name. */
const UNIT_NAMES: Record<string, MessageKey> = {
  C62: 'unit.C62',
  KGM: 'unit.KGM',
  GRM: 'unit.GRM',
  LTR: 'unit.LTR',
  MTR: 'unit.MTR',
  MTK: 'unit.MTK',
  HUR: 'unit.HUR',
  DAY: 'unit.DAY',
  SET: 'unit.SET',
  KMT: 'unit.KMT',
}

export function UnitsJournal() {
  const intl = useIntl()
  return (
    <CatalogJournal<Unit>
      title="nav.item.units"
      url="/api/catalog/units"
      columns={[
        { label: 'journal.column.code', cell: (unit) => unit.code },
        {
          label: 'journal.column.name',
          cell: (unit) =>
            unit.code in UNIT_NAMES
              ? intl.formatMessage(message(UNIT_NAMES[unit.code]))
              : intl.formatMessage(message('sales.missing')),
        },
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

export function PriceListsJournal() {
  const intl = useIntl()
  return (
    <CatalogJournal<PriceList>
      title="nav.item.priceLists"
      url="/api/catalog/price-lists"
      exportList={LIST_EXPORTS.priceLists}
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
      rowKey={(list) => list.id}
    />
  )
}
