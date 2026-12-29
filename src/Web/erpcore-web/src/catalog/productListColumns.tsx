/*
 * The two columns the product list has beside the record's own fields (ERPCO-808): the price a customer pays today by the
 * company's default price list, and the stock of the own shop. One read of each for the page on screen; no cost price.
 */
import { useEffect, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited, onlyWarehouse } from '../auth/session'
import type { SelectionRow } from '../components/SelectionDialog'
import { useWindowState } from '../components/windowContext'
import { PriceCell, usePriceColumn } from '../documents/priceColumn'
import { StockCell, useStockColumn } from '../documents/stockColumn'
import { message } from '../i18n/locale'
import type { RecordView } from '../metadata/types'
import { listPriceLists, type PriceList } from '../sales/api'
import { useCompanyToday } from '../today'

export type ExtraColumn = {
  key: string
  head: string
  /** The class of its cells, which a phone's card is laid out by. */
  className: string
  cell: (record: RecordView) => ReactNode
}

const rowOf = (record: RecordView): SelectionRow => ({
  id: record.id,
  label: String(record.data.name ?? record.data.code ?? ''),
  cells: [],
  unitCode: typeof record.data.unit === 'string' ? record.data.unit : undefined,
  service: record.data.kind === 'service',
})

/** `records` is the page on screen, undefined for a list of anything but products: then nothing is read and nothing added. */
export function useProductListColumns(records: readonly RecordView[] | undefined): {
  note: string | null
  columns: ExtraColumn[]
} {
  const intl = useIntl()
  const { user } = useAuth()
  const { shown, visit } = useWindowState()
  const products = records !== undefined
  // The price list routes are for people who write sales documents.
  const mayPrice = products && can(user, 'sales.write')
  const [list, setList] = useState<PriceList>()
  const today = useCompanyToday(undefined, mayPrice)
  const rows = (records ?? []).map(rowOf)

  useEffect(() => {
    if (!mayPrice) return
    const abort = new AbortController()
    listPriceLists(abort.signal).then(
      (lists) => !abort.signal.aborted && Array.isArray(lists) && setList(lists.find((one) => one.isDefault)),
      // Without the list there is no price column.
      () => undefined,
    )
    return () => abort.abort()
  }, [mayPrice, visit])

  const prices = usePriceColumn(mayPrice && list ? { listId: list.id, on: today } : undefined, rows, shown)
  const stock = useStockColumn(
    products && user && can(user, 'inventory.read')
      ? {
          // The own shop of a member limited to one; otherwise every warehouse the member has, added up.
          warehouseId: onlyWarehouse(user) || null,
          always: true,
          userId: user.userId,
          own: isLimited(user) ? (user.warehouseIds ?? []) : null,
        }
      : undefined,
    rows,
    shown,
  )

  const columns: ExtraColumn[] = []
  if (prices) {
    columns.push({
      key: 'price',
      head: prices.heading,
      className: 'amount product-price',
      cell: (record) => <PriceCell column={prices} row={record} />,
    })
  }

  if (stock) {
    columns.push({
      key: 'stock',
      head: intl.formatMessage(message('pickStock.columnHead'), { place: stock.heading }),
      className: 'amount product-stock',
      cell: (record) => <StockCell column={stock} row={rowOf(record)} />,
    })
  }

  return {
    note: prices && list ? intl.formatMessage(message('pickPrice.listToday'), { list: list.name }) : null,
    columns,
  }
}
