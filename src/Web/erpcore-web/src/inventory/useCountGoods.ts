import { useCallback, useEffect, useState } from 'react'
import type { PaperState } from '../documents/usePrintSheet'
import { getJson } from '../journal/api'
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

type StockRow = Split & { productId: string; code: string; name: string; unit: string; quantity: string }

/** The goods are Azerbaijani names whatever the screen's language is. */
const { compare } = new Intl.Collator('az', { numeric: true })

type Named = { name: string; code: string; series: string | null }

/** By name, then code, then series. */
export const byGoodsName = (a: Named, b: Named) =>
  compare(a.name, b.name) || compare(a.code, b.code) || compare(a.series ?? '', b.series ?? '')

/** Everything with stock in the warehouse, by name, in one read. A switched-off product that still has stock is counted too. */
export async function loadCountGoods(warehouseId: string, signal: AbortSignal): Promise<CountGoods[]> {
  const query = new URLSearchParams({ warehouseId })
  const stock = await getJson<StockRow[]>(`/api/inventory/stock/goods?${query.toString()}`, signal)
  return stock
    .flatMap(({ productId, code, name, unit, quantity, parts }): CountGoods[] => {
      const goods = { productId, code, name, unit }
      const series = bySeries(parts)
      if (series.length === 0) return [{ key: productId, ...goods, seriesId: null, series: null, quantity }]
      return series.map((part) => ({ key: `${productId}|${part.id ?? ''}`, ...goods, seriesId: part.id, series: part.name, quantity: part.quantity }))
    })
    .sort(byGoodsName)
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
