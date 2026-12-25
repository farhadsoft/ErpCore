import { useCallback, useEffect, useState } from 'react'
import { useWindowState } from '../components/windowContext'
import { getUnpostedSales, type UnpostedSales } from './api'

export type UnpostedCheck = {
  /** False when there is nothing to look for: no warehouse, no product, or a count this member cannot post. */
  on: boolean
  /** The answer to the read in hand: null when it failed, undefined while it is out. */
  fresh: UnpostedSales | null | undefined
  /** The last answer for the same warehouse and products, which stays on the form while a new one is read. */
  last: UnpostedSales | null | undefined
  /** Another number for every read. */
  read: number
  again: () => void
}

/**
 * The unposted invoices and returns that hold a counted product (decision 148): read when the warehouse and the products
 * are on the form, again when they change, when the person comes back to the window, and on request.
 */
export function useUnpostedCheck(warehouseId: string, productIds: string[], enabled: boolean): UnpostedCheck {
  const { visit } = useWindowState()
  const [attempt, setAttempt] = useState(0)
  // Sorted and without repeats: moving a line must not read again.
  const products = [...new Set(productIds.filter(Boolean))].sort().join(',')
  const asked = enabled && warehouseId && products ? `${warehouseId} ${products}` : ''
  const read = attempt + visit
  const [answer, setAnswer] = useState<{ asked: string; read: number; found: UnpostedSales | null } | null>(null)

  useEffect(() => {
    if (!asked) return
    const [warehouse, ids] = asked.split(' ')
    const abort = new AbortController()
    getUnpostedSales(warehouse, ids.split(','), abort.signal).then(
      (found) => !abort.signal.aborted && setAnswer({ asked, read, found }),
      () => !abort.signal.aborted && setAnswer({ asked, read, found: null }),
    )
    return () => abort.abort()
  }, [asked, read])

  const same = answer?.asked === asked ? answer : null
  return {
    on: asked !== '',
    fresh: same?.read === read ? same.found : undefined,
    last: same?.found,
    read,
    again: useCallback(() => setAttempt((previous) => previous + 1), []),
  }
}
