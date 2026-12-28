import { useEffect, useRef, useState } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { listSeries } from './api'

type SeriesRead = {
  names: ReadonlyMap<string, string>
  /** Every product asked for has answered, or this person may not read series at all. */
  complete: boolean
}

/**
 * The names of the series of these products, by series id, for a document that is only read: asked for whether or not the
 * product is still kept by series.
 */
export function useSeriesNames(productIds: readonly string[]): ReadonlyMap<string, string> {
  return useSeriesRead(productIds).names
}

/**
 * The same, and whether all of them are read. A read that fails calls `onFailed` (keep it stable) with the attempt it is by
 * then; a new `attempt` reads again what is missing.
 */
export function useSeriesRead(productIds: readonly string[], attempt = 0, onFailed?: (attempt: number) => void): SeriesRead {
  const { user } = useAuth()
  const reads = can(user, 'catalog.read')
  const [read, setRead] = useState<{ names: ReadonlyMap<string, string>; products: ReadonlySet<string> }>({
    names: new Map(),
    products: new Set(),
  })
  const asked = useRef(new Set<string>())
  const latest = useRef(attempt)
  const ids = [...new Set(productIds.filter(Boolean))]
  const wanted = ids.join(',')

  useEffect(() => {
    latest.current = attempt
    if (!reads || !wanted) return
    for (const productId of wanted.split(',')) {
      if (asked.current.has(productId)) continue
      asked.current.add(productId)
      listSeries(productId).then(
        (list) =>
          setRead((current) => ({
            names: new Map([...current.names, ...list.map((one) => [one.id, one.value] as const)]),
            products: new Set([...current.products, productId]),
          })),
        () => {
          asked.current.delete(productId)
          onFailed?.(latest.current)
        },
      )
    }
  }, [reads, wanted, attempt, onFailed])

  return { names: read.names, complete: !reads || ids.every((id) => read.products.has(id)) }
}
