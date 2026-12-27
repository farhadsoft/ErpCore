/*
 * The reads of the stock screen (GH #893): products by name or code, one product by its barcode or exact code, and the
 * quantities of a page of products. Nothing here reads a cost or a price, and only the fields below are kept from an answer.
 */
import { getJson, type Warehouse } from '../journal/api'
import { getRecord, listRecords } from '../metadata/api'
import type { RecordView } from '../metadata/types'
import type { Split } from '../series/parts'

/** Products a page of the search holds; the barcode and exact-code hits come on top, well inside the stock read's 100 ids. */
export const PAGE_SIZE = 50

export type Product = {
  id: string
  code: string
  name: string
  unit: string
  service: boolean
  /** Switched off or marked for deletion: listed only while it still has stock. */
  retired: boolean
}

export type Quantity = Split & { warehouseId: string; quantity: string }

export type Page = { products: Product[]; stock: ReadonlyMap<string, readonly Quantity[]> }

export type Found = {
  pages: Page[]
  /** Products whose code or barcode is exactly the search; they lead the first page. */
  exact: string[]
  next: string | null
  warehouses: Warehouse[]
}

type StockLine = Split & { productId: string; warehouseId: string; quantity: string }

export const hasStock = (page: Page, product: Product) => (page.stock.get(product.id)?.length ?? 0) > 0

export const listed = (page: Page) => page.products.filter((product) => !product.retired || hasStock(page, product))

const productOf = (record: RecordView): Product => ({
  id: record.id,
  code: String(record.data.code ?? ''),
  name: String(record.data.name ?? ''),
  unit: String(record.data.unit ?? ''),
  service: record.data.kind === 'service',
  retired: record.data.isActive === false || record.markedForDeletion === true,
})

/** The quantities of a page, in one request. */
async function readStock(products: readonly Product[], signal: AbortSignal): Promise<Page['stock']> {
  const stock = new Map<string, Quantity[]>()
  if (products.length === 0) return stock

  const query = new URLSearchParams(products.map((product) => ['productId', product.id]))
  for (const line of await getJson<StockLine[]>(`/api/inventory/stock?${query.toString()}`, signal)) {
    const held = stock.get(line.productId)
    const quantity = {
      warehouseId: line.warehouseId,
      quantity: line.quantity,
      parts: line.parts,
      sellableQuantity: line.sellableQuantity,
    }
    if (held) held.push(quantity)
    else stock.set(line.productId, [quantity])
  }

  return stock
}

const search = (q: string, cursor: string | null, signal: AbortSignal) =>
  listRecords('product', { q, sort: 'name', limit: PAGE_SIZE, cursor: cursor ?? undefined, signal })

/** The products whose barcode, or else whose code, is exactly `q`. The product search reads no barcodes. */
async function exactMatches(q: string, among: readonly RecordView[], signal: AbortSignal): Promise<RecordView[]> {
  const [barcodes, coded] = await Promise.all([
    getJson<{ productId: string }[]>(`/api/catalog/barcodes?${new URLSearchParams({ code: q }).toString()}`, signal),
    // A code holds at most 64 characters, and the filter refuses a longer value.
    q.length <= 64
      ? listRecords('product', { where: [{ field: 'code', op: 'eq', value: q }], limit: 1, signal }).then((page) => page.items)
      : [],
  ])

  const hits = new Map<string, RecordView>()
  for (const { productId } of barcodes) {
    const known = [...coded, ...among].find((record) => record.id === productId)
    hits.set(productId, known ?? (await getRecord('product', productId, signal)))
  }
  for (const record of coded) hits.set(record.id, record)

  return [...hits.values()]
}

/**
 * Pages of the search from `cursor` on (null: the start): `count` of them, and then on until a page lists something, so that
 * products hidden as retired never leave an empty screen with more behind it.
 */
async function readPages(q: string, cursor: string | null, count: number, signal: AbortSignal) {
  const pages: Page[] = []
  let exact: string[] = []
  let next = cursor

  do {
    const first = pages.length === 0 && cursor === null
    const found = await search(q, next, signal)
    const hits = first ? await exactMatches(q, found.items, signal) : []
    if (first) exact = hits.map((record) => record.id)
    const rest = found.items.filter((record) => !exact.includes(record.id))
    const products = [...hits, ...rest].map(productOf)
    pages.push({ products, stock: await readStock(products, signal) })
    next = found.nextCursor
  } while (next !== null && (pages.length < count || listed(pages[pages.length - 1]).length === 0))

  return { pages, exact, next }
}

export async function findStock(q: string, count: number, signal: AbortSignal): Promise<Found> {
  const [read, warehouses] = await Promise.all([
    readPages(q, null, count, signal),
    getJson<Warehouse[]>('/api/inventory/warehouses', signal),
  ])
  return { ...read, warehouses }
}

/** The next page of a search already on screen. `exact` are its first page's hits, which must not show twice. */
export async function moreStock(q: string, shown: Found, signal: AbortSignal): Promise<Found> {
  const read = await readPages(q, shown.next, 1, signal)
  const pages = read.pages.map((page) => ({
    ...page,
    products: page.products.filter((product) => !shown.exact.includes(product.id)),
  }))
  return { ...shown, pages: [...shown.pages, ...pages], next: read.next }
}
