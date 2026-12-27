import { useEffect, useState } from 'react'
import { useWindowState } from '../components/windowContext'
import { getOrder, type OrderDetail, type OrderStates } from '../sales/orders'

/**
 * What is paid, moved and sold of the order on screen; null while there is nothing true to show. A read of the order says it; the
 * answer to a save does not, and money taken or given back changes "paid", so both read the order again. Only these three fields
 * are taken from that read: the form keeps the order and the version it has. `money` changes with every movement of the order's
 * money and is null until the first read of it. A payment on the order's invoice, made in another window, moves no money of the
 * order, so showing the window again reads the states too; what was there stays on screen until that read answers.
 * `formReads` says the form reads the whole order for this showing, so the states come with that and are not read twice. It is
 * asked only on the render that shows the window: a form clean again later has read nothing for this showing.
 */
export function useOrderStates(order: OrderDetail | null, money: string | null, formReads = false): OrderStates | null {
  const { visit } = useWindowState()
  // How often the money has moved since its first read.
  const [seen, setSeen] = useState({ money, moves: 0 })
  if (money !== null && money !== seen.money) setSeen({ money, moves: seen.money === null ? 0 : seen.moves + 1 })
  const { moves } = seen
  // How often it had moved, and its window been shown, when this order was read.
  const [at, setAt] = useState({ order, moves: 0, visit })
  if (at.order !== order) setAt({ order, moves, visit })
  const [shownAt, setShownAt] = useState(visit)
  if (shownAt !== visit) {
    setShownAt(visit)
    if (formReads) setAt((last) => ({ ...last, visit }))
  }
  // An order read before a movement says the old figure; after its window is shown again it may say one.
  const old = order !== null && (order.sold === undefined || (at.order === order && moves > at.moves))
  const stale = old || (order !== null && at.order === order && visit > at.visit)
  const [read, setRead] = useState<{ order: OrderDetail; moves: number; states: OrderStates | null } | null>(null)

  useEffect(() => {
    if (!order || !stale) return
    const abort = new AbortController()
    getOrder(order.id, abort.signal).then(
      (states) => !abort.signal.aborted && setRead({ order, moves, states }),
      () => !abort.signal.aborted && setRead({ order, moves, states: null }),
    )
    return () => abort.abort()
  }, [order, stale, moves, visit])

  if (!stale) return order
  if (read?.order === order && read.moves === moves) return read.states
  return old ? null : order
}
