import { useEffect, useState } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited } from '../auth/session'
import { useWindowState } from '../components/windowContext'
import { getUnpaidRetail, type UnpaidRetail } from './api'

/** What the line has to say: who owes, or that it could not be found out. */
export type UnpaidRetailState = { unpaid: UnpaidRetail } | { unpaid: null; cause: unknown; retry: () => void }

/**
 * The retail sales that owe money again (ERPCO-725), of one shop or, with an empty one, of the company. Read when the screen
 * opens, when its window is shown again and when `generation` changes. Null while there is nothing to say: none owes, or the
 * member may not read payments or is limited to shops. A read that failed says so: no line would read as "nobody owes".
 */
export function useUnpaidRetail(warehouseId: string, wanted = true, generation = 0): UnpaidRetailState | null {
  const { user } = useAuth()
  const allowed = wanted && can(user, 'payments.read') && !isLimited(user)
  const { visit } = useWindowState()
  const [tries, setTries] = useState(0)
  const [answer, setAnswer] = useState<{ warehouseId: string; unpaid: UnpaidRetail | null; cause?: unknown } | null>(null)

  useEffect(() => {
    if (!allowed) return
    const abort = new AbortController()
    getUnpaidRetail(warehouseId, abort.signal).then(
      (unpaid) => !abort.signal.aborted && setAnswer({ warehouseId, unpaid }),
      (cause: unknown) => !abort.signal.aborted && setAnswer({ warehouseId, unpaid: null, cause }),
    )
    return () => abort.abort()
  }, [allowed, warehouseId, visit, generation, tries])

  // Another shop's answer is never shown while this shop's is on the way.
  if (!allowed || answer?.warehouseId !== warehouseId) return null
  if (!answer.unpaid) return { unpaid: null, cause: answer.cause, retry: () => setTries((count) => count + 1) }
  return answer.unpaid.invoices?.length ? { unpaid: answer.unpaid } : null
}
