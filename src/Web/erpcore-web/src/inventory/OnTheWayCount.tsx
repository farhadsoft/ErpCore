import { useEffect, useState } from 'react'
import { listOnTheWay, ON_THE_WAY_LIMIT, onTransitChange } from './transit'

/**
 * How many transfers are still on the way, beside the menu item (decision 55). Read when another screen is opened and after
 * a transfer is received; a failed read shows no number.
 */
export function OnTheWayCount({ itemId }: { itemId: string | null }) {
  const [count, setCount] = useState(0)
  const [changes, setChanges] = useState(0)
  useEffect(() => onTransitChange(() => setChanges((previous) => previous + 1)), [])
  useEffect(() => {
    const abort = new AbortController()
    listOnTheWay('', abort.signal).then(
      (rows) => !abort.signal.aborted && setCount(rows.length),
      () => !abort.signal.aborted && setCount(0),
    )
    return () => abort.abort()
  }, [itemId, changes])
  return count > 0 ? <span className="nav-count">{count >= ON_THE_WAY_LIMIT ? `${count}+` : count}</span> : null
}
