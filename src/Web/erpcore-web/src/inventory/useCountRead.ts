import { useCallback, useEffect, useState } from 'react'
import { useWindowState } from '../components/windowContext'

export type CountRead<T> = {
  /** False when there is nothing to look for: no warehouse, no product, or a count this member cannot post. */
  on: boolean
  /** The answer to the read in hand: null when it failed, undefined while it is out. */
  fresh: T | null | undefined
  /** The last answer for this warehouse, which stays on the form while a new one is read, whatever the products. */
  last: T | null | undefined
  /** Another number for every read. */
  read: number
  again: () => void
}

/**
 * What the count form is warned about, of the counted products: read when the warehouse and the products are on the form,
 * again when they change, when the person comes back to the window, and on request.
 */
export function useCountRead<T>(
  /** The same function on every render. */
  load: (warehouseId: string, productIds: string[], signal: AbortSignal) => Promise<T>,
  warehouseId: string,
  productIds: string[],
  enabled: boolean,
): CountRead<T> {
  const { visit } = useWindowState()
  const [attempt, setAttempt] = useState(0)
  // Sorted and without repeats: moving a line must not read again.
  const products = [...new Set(productIds.filter(Boolean))].sort().join(',')
  const asked = enabled && warehouseId && products ? `${warehouseId} ${products}` : ''
  const read = attempt + visit
  const [answer, setAnswer] = useState<{ asked: string; read: number; found: T | null } | null>(null)

  useEffect(() => {
    if (!asked) return
    const [warehouse, ids] = asked.split(' ')
    const abort = new AbortController()
    load(warehouse, ids.split(','), abort.signal).then(
      (found) => !abort.signal.aborted && setAnswer({ asked, read, found }),
      () => !abort.signal.aborted && setAnswer({ asked, read, found: null }),
    )
    return () => abort.abort()
  }, [load, asked, read])

  const same = answer?.asked === asked ? answer : null
  // Counting another line asks for another product: the box must not give way to "checking" each time (ERPCO-805).
  const known = asked && answer?.asked.startsWith(`${warehouseId} `) ? answer : null
  return {
    on: asked !== '',
    fresh: same?.read === read ? same.found : undefined,
    last: known?.found,
    read,
    again: useCallback(() => setAttempt((previous) => previous + 1), []),
  }
}
