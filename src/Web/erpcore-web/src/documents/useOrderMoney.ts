import { useEffect, useState } from 'react'
import { useWindowState } from '../components/windowContext'
import { getAdvances, type OrderAdvances } from '../sales/advances'
import { useFailureText } from './useFailureText'
import type { Said } from '../i18n/useProblemTitle'

/** True for an amount above zero, as the server writes it. */
export const above = (amount: string) => !/^(-.*|0*(\.0*)?)$/.test(amount)

type Read = { orderId: string; money: OrderAdvances | null; failure: Said | null }

/**
 * The money taken on a stored order. It is read again when the order changes (`revision`), when its window is shown again and after
 * `reread`; the last answer stays on screen meanwhile. A read that fails drops it: old figures are not shown as if they were true.
 * Without `enabled` nothing is asked and nothing is answered.
 */
export function useOrderMoney(orderId: string | undefined, enabled: boolean, revision: string) {
  const reason = useFailureText()
  const { visit } = useWindowState()
  const [read, setRead] = useState<Read | null>(null)
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    if (!enabled || !orderId) return
    const abort = new AbortController()
    getAdvances(orderId, abort.signal).then(
      (money) => !abort.signal.aborted && setRead({ orderId, money, failure: null }),
      (cause: unknown) => !abort.signal.aborted && setRead({ orderId, money: null, failure: reason(cause) }),
    )
    return () => abort.abort()
    // The failure text reads the locale; a language change must not read the money again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [orderId, enabled, revision, visit, attempt])

  const current = enabled && read && read.orderId === orderId ? read : null
  return {
    money: current?.money ?? null,
    failure: current?.failure ?? null,
    reread: () => setAttempt((previous) => previous + 1),
  }
}
