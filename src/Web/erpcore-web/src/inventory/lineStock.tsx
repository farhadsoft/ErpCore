/*
 * What the sending warehouse holds, under the quantity of a transfer or write-off line (decision 206, ERPCO-926). Quantities
 * only, no cost. A warning at most: nothing is blocked here, the server refuses what it must.
 */
import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { unitName } from '../catalog/unitName'
import { WarningIcon } from '../components/icons'
import { useWindowState } from '../components/windowContext'
import { isShort } from '../documents/stockColumn'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatTrimmedQuantity } from '../i18n/format'
import { message } from '../i18n/locale'
import { getJson } from '../journal/api'
import { addDecimals } from '../journal/decimal'
import { normalizeDecimal } from '../metadata/fields'

type StockRow = { productId: string; warehouseId: string; quantity: string }

/** The server answers for this many products at a time. */
const MOST = 100

/**
 * The stock of the lines' products, read again each time the window is returned to and when `refresh` changes. The answer
 * is undefined while a product is not read, or the read failed; null is none in the warehouse.
 */
export function useLineStock(products: readonly string[], on: boolean, refresh: unknown) {
  const { visit } = useWindowState()
  const wanted = on ? [...new Set(products.filter(Boolean))].sort().join(',') : ''
  const [read, setRead] = useState<{ ids: ReadonlySet<string>; rows: StockRow[] } | null>(null)

  useEffect(() => {
    if (!wanted) return
    const ids = wanted.split(',')
    const abort = new AbortController()
    const asked = Array.from({ length: Math.ceil(ids.length / MOST) }, (_, index) => {
      const query = new URLSearchParams(ids.slice(index * MOST, (index + 1) * MOST).map((id) => ['productId', id]))
      return getJson<StockRow[]>(`/api/inventory/stock?${query.toString()}`, abort.signal)
    })
    Promise.all(asked).then(
      (answers) => {
        if (abort.signal.aborted) return
        setRead(answers.every((rows) => Array.isArray(rows)) ? { ids: new Set(ids), rows: answers.flat() } : null)
      },
      () => !abort.signal.aborted && setRead(null),
    )
    return () => abort.abort()
  }, [wanted, visit, refresh])

  return (productId: string, warehouseId: string): string | null | undefined => {
    if (!on || !read?.ids.has(productId)) return undefined
    const held = read.rows.filter((row) => row.productId === productId && row.warehouseId === warehouseId)
    return held.length > 0 ? addDecimals(held.map((row) => row.quantity)) : null
  }
}

/** What the lines of one product ask for together: they are taken from the same stock. A line without a number adds nothing. */
export function neededOf(lines: readonly { productId: string; quantity: string }[], productId: string): string | undefined {
  const typed = lines
    .filter((line) => line.productId === productId)
    .map((line) => normalizeDecimal(line.quantity.trim()))
    .filter((quantity) => addDecimals([quantity]) !== null)
  return addDecimals(typed) ?? undefined
}

/** "Warehouse: 24 pieces", "… · not enough" or "… none"; nothing while the stock or the warehouse's name is not known. */
export function LineStock({
  stock,
  warehouse,
  needed,
  unit,
}: {
  stock: string | null | undefined
  warehouse: string
  /** What the lines of this product ask for, from `neededOf`. */
  needed: string | undefined
  unit: string | null | undefined
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  if (stock === undefined || !warehouse) return null

  const short = stock !== null && isShort(stock, needed)
  const figure = stock === null ? '' : `${formatTrimmedQuantity(stock, format)} ${unit ? unitName(intl, unit) : ''}`.trim()
  const said =
    stock === null
      ? intl.formatMessage(message('pickStock.none'))
      : short
        ? intl.formatMessage(message('pickStock.short'), { quantity: figure })
        : figure
  const whole = `${warehouse}: ${said}`

  return (
    <small className="line-stock">
      {stock === null || short ? (
        <span className="stock-warn">
          <WarningIcon />
          {whole}
        </span>
      ) : (
        whole
      )}
    </small>
  )
}
