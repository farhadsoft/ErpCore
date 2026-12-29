import { useCallback, useEffect, useState } from 'react'
import type { PaperState } from '../documents/usePrintSheet'
import { getJson } from '../journal/api'
import { listRecords } from '../metadata/api'
import type { RecordView } from '../metadata/types'
import { bySeries, type Split } from '../series/parts'

/** One line to count: a product, or one series of it. */
export type CountGoods = {
  key: string
  productId: string
  seriesId: string | null
  code: string
  name: string
  unit: string
  series: string | null
  /** What the books have of it. For the question before posting only: a count is blind while it is typed and printed. */
  quantity: string
}

type StockRow = Split & { productId: string; quantity: string }

/** The most one request takes, of the records and of the stock read alike. */
const PAGE = 100

/** The goods are Azerbaijani names whatever the screen's language is. */
const { compare } = new Intl.Collator('az', { numeric: true })

type Named = { name: string; code: string; series: string | null }

/** By name, then code, then series. */
export const byGoodsName = (a: Named, b: Named) =>
  compare(a.name, b.name) || compare(a.code, b.code) || compare(a.series ?? '', b.series ?? '')

/** What of these products lies in the warehouse. */
async function inWarehouse(products: readonly RecordView[], warehouseId: string, signal: AbortSignal): Promise<CountGoods[]> {
  if (products.length === 0) return []
  const query = new URLSearchParams([...products.map(({ id }) => ['productId', id]), ['warehouseId', warehouseId]])
  const stock = await getJson<StockRow[]>(`/api/inventory/stock?${query.toString()}`, signal)
  const byId = new Map(products.map((product) => [product.id, product.data]))
  return stock.flatMap(({ productId, quantity, parts }) => {
    const data = byId.get(productId)
    if (!data) return []
    const goods = { productId, code: String(data.code ?? ''), name: String(data.name ?? ''), unit: String(data.unit ?? '') }
    const series = bySeries(parts)
    if (series.length === 0) return [{ key: productId, ...goods, seriesId: null, series: null, quantity }]
    return series.map((part) => ({ key: `${productId}|${part.id ?? ''}`, ...goods, seriesId: part.id, series: part.name, quantity: part.quantity }))
  })
}

/** Every product with stock in the warehouse, by name. A switched-off product that still has stock is counted too. */
export async function loadCountGoods(warehouseId: string, signal: AbortSignal): Promise<CountGoods[]> {
  const reads: Promise<CountGoods[]>[] = []
  let cursor: string | undefined
  do {
    const page = await listRecords('product', { sort: 'name', limit: PAGE, cursor, signal })
    const read = inWarehouse(page.items, warehouseId, signal)
    // It is awaited below; a page of products that fails first must not leave this one's failure unheard.
    read.catch(() => undefined)
    reads.push(read)
    cursor = page.nextCursor ?? undefined
  } while (cursor)
  return (await Promise.all(reads)).flat().sort(byGoodsName)
}

type Answer = { warehouseId: string; attempt: number; goods: CountGoods[] | null }

/** The goods of the chosen warehouse. An answer for another warehouse, or of an earlier attempt, is never shown for this one. */
export function useCountGoods(warehouseId: string): { goods: CountGoods[]; state: PaperState; readAgain: () => void } {
  const [answer, setAnswer] = useState<Answer | null>(null)
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    if (!warehouseId) return
    const abort = new AbortController()
    const answered = (goods: CountGoods[] | null) => !abort.signal.aborted && setAnswer({ warehouseId, attempt, goods })
    loadCountGoods(warehouseId, abort.signal).then(answered, () => answered(null))
    return () => abort.abort()
  }, [warehouseId, attempt])

  const current = answer?.warehouseId === warehouseId && answer.attempt === attempt ? answer : null
  const readAgain = useCallback(() => setAttempt((previous) => previous + 1), [])
  return { goods: current?.goods ?? [], state: !current ? 'loading' : current.goods ? 'ready' : 'failed', readAgain }
}
