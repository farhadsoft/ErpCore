import { normalizeDecimal } from '../../metadata/fields'
import type { DraftInput, FillProduct, PriceDocument } from './api'
import { changeByPercent, priceUnits, type Method, type Step } from './percent'

/*
 * The table of a price setting document: one row per product, one column per price type. A cell holds what was typed; the current
 * price beside it is read from the server and never written back.
 */

export type PriceRow = {
  key: string
  /** `''` until a product is chosen. */
  productId: string
  name: string
  unit: string
  /** The new price per price type, as typed; an empty or missing one changes nothing. */
  cells: Record<string, string>
}

/** Current prices by `cellKey`: the price, or `null` where the product has none in that type. A missing key was not read yet. */
export type Current = Readonly<Record<string, string | null>>

export const cellKey = (productId: string, listId: string) => `${productId}:${listId}`

export const emptyRow = (key: string): PriceRow => ({ key, productId: '', name: '', unit: '', cells: {} })

const typed = (row: PriceRow, listId: string) => row.cells[listId]?.trim() ?? ''

const isBlank = (row: PriceRow) => row.productId === '' && Object.values(row.cells).every((value) => value.trim() === '')

export function rowsOf(document: PriceDocument, newKey: () => string): PriceRow[] {
  return document.lines.map((line) => ({
    key: newKey(),
    productId: line.productId,
    name: line.name || line.code,
    unit: line.unitCode,
    cells: Object.fromEntries(line.cells.map((cell) => [cell.priceListId, cell.newUnitPrice ?? ''])),
  }))
}

/** What a read of current prices says about these products in these price types. */
export function currentOf(productIds: string[], listIds: string[], products: FillProduct[]): Record<string, string | null> {
  const read: Record<string, string | null> = {}
  for (const productId of productIds) for (const listId of listIds) read[cellKey(productId, listId)] = null
  for (const product of products) {
    for (const price of product.prices) read[cellKey(product.productId, price.priceListId)] = price.unitPrice
  }

  return read
}

/** Adds the products that have no row yet, after the rows that hold something. Typed prices are never touched. */
export function addProducts(rows: PriceRow[], products: FillProduct[], newKey: () => string): PriceRow[] {
  const kept = rows.filter((row) => !isBlank(row))
  const present = new Set(kept.map((row) => row.productId))
  const added = products
    .filter((product) => !present.has(product.productId))
    .map((product) => ({
      key: newKey(),
      productId: product.productId,
      name: product.name || product.code,
      unit: product.unitCode,
      cells: {},
    }))
  return [...kept, ...added]
}

/** Copies the source price of every product into the `target` column; with `keepTyped` a filled cell stays as it is. */
export function copyPrices(
  rows: PriceRow[],
  products: FillProduct[],
  target: string,
  keepTyped: boolean,
  newKey: () => string,
): PriceRow[] {
  const source = new Map(products.flatMap((product) => (product.fromPrice ? [[product.productId, product.fromPrice]] : [])))
  return addProducts(
    rows,
    products.filter((product) => source.has(product.productId)),
    newKey,
  ).map((row) => {
    const price = source.get(row.productId)
    if (price === undefined || (keepTyped && typed(row, target) !== '')) return row
    return { ...row, cells: { ...row.cells, [target]: price } }
  })
}

export type PercentRequest = { listIds: string[]; percent: string; step: Step; method: Method }

/** One cell a change by % reaches: what it holds now (the typed price, else the current one) and what it would become. */
export type PercentCell = {
  key: string
  name: string
  listId: string
  now: string
  result: string
  refused: 'negative' | 'tooLarge' | null
}

/** Every cell the change reaches, in the table's order. A cell with no typed and no current price is left out. */
export function percentCells(rows: PriceRow[], current: Current, request: PercentRequest): PercentCell[] {
  return rows.flatMap((row) =>
    request.listIds.flatMap((listId) => {
      if (row.productId === '') return []
      const now = typed(row, listId) || current[cellKey(row.productId, listId)]
      if (!now) return []
      const changed = changeByPercent(now, request.percent, request.step, request.method)
      if (changed === null) return []
      return [
        {
          key: row.key,
          name: row.name,
          listId,
          now: normalizeDecimal(now),
          result: changed.kind === 'tooLarge' ? '' : changed.value,
          refused: changed.kind === 'price' ? null : changed.kind,
        },
      ]
    }),
  )
}

/** Writes the results of a change by %; nothing is written when one of them is refused. */
export function applyPercent(rows: PriceRow[], cells: PercentCell[]): PriceRow[] {
  if (cells.some((cell) => cell.refused)) return rows
  return rows.map((row) => {
    const own = cells.filter((cell) => cell.key === row.key)
    if (own.length === 0) return row
    return { ...row, cells: { ...row.cells, ...Object.fromEntries(own.map((cell) => [cell.listId, cell.result])) } }
  })
}

/** A zero that the document leaves unwritten. */
export const skipsZero = (value: string, zeroPricesOff: boolean) => zeroPricesOff && priceUnits(value) === 0n

/** Whether posting would write at least one price. */
export function writesAPrice(rows: PriceRow[], listIds: string[], zeroPricesOff: boolean): boolean {
  return rows.some((row) =>
    listIds.some((listId) => {
      const value = typed(row, listId)
      return value !== '' && !skipsZero(value, zeroPricesOff)
    }),
  )
}

export type RowFault = { id: string; row: number; kind: 'price' | 'product' | 'duplicate'; listId?: string }

/** What the server would refuse, by row number as the table shows it. */
export function rowFaults(rows: PriceRow[], listIds: string[]): RowFault[] {
  const seen = new Set<string>()
  return rows.flatMap((row, index) => {
    const faults: RowFault[] = listIds
      .filter((listId) => typed(row, listId) !== '' && priceUnits(typed(row, listId)) === null)
      .map((listId) => ({ id: cellKey(row.key, listId), row: index + 1, kind: 'price', listId }))
    if (row.productId === '') {
      if (!isBlank(row)) faults.push({ id: `${row.key}:product`, row: index + 1, kind: 'product' })
    } else if (seen.has(row.productId)) {
      faults.push({ id: `${row.key}:duplicate`, row: index + 1, kind: 'duplicate' })
    }

    seen.add(row.productId)
    return faults
  })
}

/** The rows a save sends: those with a product, in the order shown. */
export const sentRows = (rows: PriceRow[]) => rows.filter((row) => row.productId !== '')

export function inputOf(
  header: { documentDate: string; comment: string; zeroPricesOff: boolean },
  listIds: string[],
  rows: PriceRow[],
  version: number | undefined,
): DraftInput {
  return {
    ...header,
    priceListIds: listIds,
    lines: sentRows(rows).map((row) => ({
      productId: row.productId,
      cells: listIds.flatMap((listId) => {
        const value = typed(row, listId)
        return value === '' ? [] : [{ priceListId: listId, newUnitPrice: normalizeDecimal(value) }]
      }),
    })),
    version,
  }
}

/** `id` put back where it was removed from, else at the end. */
export function withList(listIds: string[], id: string, removedAt: number | undefined): string[] {
  const at = removedAt === undefined ? listIds.length : Math.min(removedAt, listIds.length)
  return [...listIds.slice(0, at), id, ...listIds.slice(at)]
}

/** The rows without a removed column's prices. */
export const withoutCells = (rows: PriceRow[], listId: string): PriceRow[] =>
  rows.map((row) => {
    if (!(listId in row.cells)) return row
    const cells = { ...row.cells }
    delete cells[listId]
    return { ...row, cells }
  })
