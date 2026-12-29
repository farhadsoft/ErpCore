import { useState } from 'react'
import type { MessageKey } from '../i18n/locale'

/** The sales journal's columns a user may hide, in the table's order. Number and Date are not among them: they name a row. */
export const COLUMNS = [
  ['customer', 'journal.column.customer'],
  ['warehouse', 'journal.column.warehouse'],
  ['amount', 'journal.column.amount'],
  ['currency', 'journal.column.currency'],
  ['payment', 'journal.column.payment'],
  ['order', 'journal.column.order'],
  ['status', 'journal.column.status'],
  ['comment', 'journal.column.comment'],
  ['employee', 'journal.column.employee'],
  ['responsible', 'journal.column.responsible'],
] as const satisfies ReadonlyArray<readonly [string, MessageKey]>

/** The orders journal's, the same way; its Date names a row. */
export const ORDER_COLUMNS = [
  ['customer', 'journal.column.customer'],
  ['lines', 'journal.column.lines'],
  ['status', 'journal.column.status'],
  ['comment', 'journal.column.comment'],
  ['responsible', 'journal.column.responsible'],
  ['paid', 'order.paid.column'],
  ['moved', 'order.moved.column'],
  ['sold', 'order.sold.column'],
] as const satisfies ReadonlyArray<readonly [string, MessageKey]>

export type ColumnId = (typeof COLUMNS)[number][0] | (typeof ORDER_COLUMNS)[number][0]

type Columns = ReadonlyArray<readonly [ColumnId, MessageKey]>

const storageKey = (view: string, userId: string) => `erpcore.journal.columns.${view}.${userId}`

/** What this user hid in this view; a storage that is blocked or holds something else hides nothing. */
function readHidden(key: string, columns: Columns): ReadonlySet<ColumnId> {
  try {
    const stored: unknown = JSON.parse(localStorage.getItem(key) ?? '[]')
    const ids = Array.isArray(stored) ? stored : []
    return new Set(columns.map(([id]) => id).filter((id) => ids.includes(id)))
  } catch {
    return new Set()
  }
}

/**
 * The hidden columns of one journal view, kept in this browser for each user apart. Without a user the choice lasts only as long
 * as the journal is open.
 */
export function useHiddenColumns(view: string, userId?: string, columns: Columns = COLUMNS) {
  const [hidden, setHidden] = useState(() => (userId ? readHidden(storageKey(view, userId), columns) : new Set<ColumnId>()))

  function toggle(id: ColumnId) {
    const next = new Set(hidden)
    if (!next.delete(id)) next.add(id)
    setHidden(next)
    if (!userId) return
    try {
      localStorage.setItem(storageKey(view, userId), JSON.stringify([...next]))
    } catch {
      // The choice still applies to the open journal.
    }
  }

  return [hidden, toggle] as const
}
