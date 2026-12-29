import { useCallback, useEffect, useState } from 'react'
import { ForbiddenError } from '../auth/apiFetch'
import { addDecimals } from '../journal/decimal'
import { named, type ProductSeries, type SeriesValue } from '../series/series'
import { loadCountGoods, type CountGoods } from './useCountGoods'

/** What the books have of one line's product and series; `'0'` for goods the warehouse does not hold. */
export function expectedQuantity(
  goods: readonly CountGoods[],
  productId: string,
  value: SeriesValue,
  series: ProductSeries | null | undefined,
): string {
  const held = goods.filter((one) => one.productId === productId)
  const id = value.id || (series ? named(series.list, value.name)?.id : undefined)
  if (id) return held.find((one) => one.seriesId === id)?.quantity ?? '0'
  if (series === null) return addDecimals(held.map((one) => one.quantity)) ?? '0'
  // A series nobody has yet: the books have nothing of it.
  if (value.name.trim()) return '0'
  return held.find((one) => one.seriesId === null)?.quantity ?? '0'
}

/** `undefined` while it is read, `null` when it could not be; `forbidden` for a member who may not read stock. */
export type Expected = CountGoods[] | 'forbidden' | null | undefined

/**
 * The warehouse as the books have it, for the question before posting (ERPCO-805): one read of the warehouse, made each time
 * the question opens. `warehouseId` is empty while nothing is asked, so nothing is held on the form, where a count is blind.
 */
export function useExpected(warehouseId: string): { goods: Expected; again: () => void } {
  const [goods, setGoods] = useState<Expected>(undefined)
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    if (!warehouseId) return
    const abort = new AbortController()
    loadCountGoods(warehouseId, abort.signal).then(
      (found) => !abort.signal.aborted && setGoods(found),
      (cause: unknown) => !abort.signal.aborted && setGoods(cause instanceof ForbiddenError ? 'forbidden' : null),
    )
    return () => {
      abort.abort()
      setGoods(undefined)
    }
  }, [warehouseId, attempt])

  return { goods, again: useCallback(() => setAttempt((previous) => previous + 1), []) }
}
