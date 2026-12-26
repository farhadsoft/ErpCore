import { useCallback, useEffect, useRef, useState } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { getTracking, hasStockStates, listSeries, seriesStock, totalStock } from './api'
import type { ProductSeries } from './series'

/** Per product: its series; `null` when it is not kept by series; absent while that is not known. */
export type SeriesBook = ReadonlyMap<string, ProductSeries | null>

/**
 * The series of the products named on a document, read once a product. `unnamed` also reads what is needed to tell how much
 * stock has no series. A read that fails leaves the product unknown and is made again when the products change: the server
 * refuses a line that lacks its series.
 */
export function useSeries(productIds: readonly string[], { unnamed = false } = {}) {
  const { user } = useAuth()
  const reads = can(user, 'catalog.read')
  const stocked = can(user, 'inventory.read')
  const [book, setBook] = useState<SeriesBook>(new Map())
  const asked = useRef(new Set<string>())
  // The company's switch, as the last answer said it: off, no product is kept by series and none need be asked about.
  const off = useRef(false)
  const wanted = [...new Set(productIds.filter(Boolean))].join(',')

  const load = useCallback(
    async (productId: string): Promise<ProductSeries | null> => {
      const tracking = await getTracking(productId)
      off.current = !tracking.isSwitchedOn
      if (!tracking.isTracked || !tracking.isSwitchedOn) return null
      const [list, stock, total] = await Promise.all([
        listSeries(productId),
        stocked ? seriesStock([productId]) : null,
        // Series quantities count New goods only: with states of its own a company's totals are not comparable.
        stocked && unnamed ? hasStockStates().then((states) => (states ? null : totalStock([productId]))) : null,
      ])
      return { list, stock, total }
    },
    [stocked, unnamed],
  )

  const read = useCallback(
    (productId: string) => {
      asked.current.add(productId)
      return load(productId).then(
        (series) => {
          setBook((current) => new Map(current).set(productId, series))
          return series
        },
        () => {
          asked.current.delete(productId)
          return undefined
        },
      )
    },
    [load],
  )

  useEffect(() => {
    if (!reads || !wanted) return
    const [first, ...rest] = wanted.split(',').filter((productId) => !asked.current.has(productId))
    if (!first) return
    for (const productId of [first, ...rest]) asked.current.add(productId)
    const one = (productId: string) =>
      (off.current ? Promise.resolve(null) : load(productId)).then(
        (series) => [productId, series] as const,
        () => void asked.current.delete(productId),
      )
    // The first answer says whether the company keeps series at all, and the screen is drawn once for the whole lot.
    void one(first).then(async (head) => {
      const found = [head, ...(await Promise.all(rest.map(one)))]
      setBook((current) => new Map([...current, ...found.flatMap((entry) => (entry ? [entry] : []))]))
    })
  }, [reads, wanted, load])

  return { book, reload: read }
}
