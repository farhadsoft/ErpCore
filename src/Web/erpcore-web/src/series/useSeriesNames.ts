import { useEffect, useRef, useState } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { listSeries } from './api'

/**
 * The names of the series of these products, by series id, for a document that is only read: asked for whether or not the
 * product is still kept by series.
 */
export function useSeriesNames(productIds: readonly string[]): ReadonlyMap<string, string> {
  const { user } = useAuth()
  const reads = can(user, 'catalog.read')
  const [names, setNames] = useState<ReadonlyMap<string, string>>(new Map())
  const asked = useRef(new Set<string>())
  const wanted = [...new Set(productIds.filter(Boolean))].join(',')

  useEffect(() => {
    if (!reads || !wanted) return
    for (const productId of wanted.split(',')) {
      if (asked.current.has(productId)) continue
      asked.current.add(productId)
      listSeries(productId).then(
        (list) => setNames((current) => new Map([...current, ...list.map((one) => [one.id, one.value] as const)])),
        () => void asked.current.delete(productId),
      )
    }
  }, [reads, wanted])

  return names
}
