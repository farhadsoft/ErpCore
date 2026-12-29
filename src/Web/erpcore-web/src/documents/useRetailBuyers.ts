import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { useWindowState } from '../components/windowContext'
import { listRetailBuyers, type RetailBuyer } from '../sales/retail'
import type { Pinned } from './ReferenceSelect'

/**
 * The company's retail buyers, read when the screen opens and again each time its window is shown (an admin may have made a shop
 * meanwhile). A read that fails leaves the last answer: the screen then behaves as without retail buyers, and the server still
 * holds every rule. `onFirst` gets the first answer only, an empty one when there is none to read. A screen that does not show
 * them yet passes `wanted` false.
 */
export function useRetailBuyers(onFirst?: (buyers: RetailBuyer[]) => void, wanted = true) {
  const allowed = can(useAuth().user, 'parties.read') && wanted
  const { visit } = useWindowState()
  const [buyers, setBuyers] = useState<RetailBuyer[]>([])
  const answered = useRef(false)
  const [settled, setSettled] = useState(false)

  const take = useCallback((list: unknown): RetailBuyer[] => {
    // An answer that is no list is no answer.
    const next = Array.isArray(list) ? (list as RetailBuyer[]) : []
    setBuyers(next)
    return next
  }, [])

  useEffect(() => {
    const first = (list: RetailBuyer[]) => {
      if (!answered.current) onFirst?.(list)
      answered.current = true
    }
    if (!allowed) {
      first([])
      return
    }
    const abort = new AbortController()
    listRetailBuyers(abort.signal).then(
      (list) => {
        if (abort.signal.aborted) return
        first(take(list))
        setSettled(true)
      },
      () => {
        if (abort.signal.aborted) return
        first([])
        setSettled(true)
      },
    )
    return () => abort.abort()
    // `onFirst` is rebuilt on every render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [allowed, visit, take])

  /** Reads again now; the last answer stands when it fails. */
  const reload = useCallback(
    async (): Promise<RetailBuyer[]> => (allowed ? take(await listRetailBuyers()) : []),
    [allowed, take],
  )

  /** `read` is false while the first read is still on its way: what depends on the buyers calls `reload` then. */
  return { buyers, reload, read: settled || !allowed }
}

/** The customer list of a document: this shop's retail buyer first, another shop's not at all. */
export function useShopChoice(buyers: RetailBuyer[], shopBuyer: RetailBuyer | undefined): Pinned | undefined {
  return useMemo(
    () =>
      buyers.length === 0
        ? undefined
        : { pinned: shopBuyer, hidden: new Set(buyers.filter((buyer) => buyer.id !== shopBuyer?.id).map((buyer) => buyer.id)) },
    [buyers, shopBuyer],
  )
}
