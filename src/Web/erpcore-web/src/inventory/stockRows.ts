import { ProblemError } from '../metadata/api'
import { seriesKey } from '../series/series'

/** One field of one line, found again by the line's key: rows are added and removed, so a number would not do. */
export type StockCell = { key: string; field: 'productId' | 'quantity' | 'unitCost' }

type Row = { key: string; productId: string; code?: string | null; series: { name: string } }

/**
 * The lines a refusal speaks of (decision 174: the message names the row): those its field pointers name, those holding the
 * short product, or those holding the product already counted or opened on the date. `sent` is what was sent, in its order;
 * an action that sends no lines passes `counted`, the same lines in the server's order, which its pointers count.
 */
export function refusedRows(cause: unknown, sent: readonly Row[], counted: readonly Row[] = sent): StockCell[] {
  if (!(cause instanceof ProblemError)) return []
  const { errors, shortage, price } = cause
  if (shortage) {
    const held = sent.filter((line) => line.productId === shortage.productId)
    const series = shortage.characteristic
    const narrowed = series ? held.filter((line) => seriesKey(line.series.name) === seriesKey(series)) : []
    return (narrowed.length > 0 ? narrowed : held).map((line) => ({ key: line.key, field: 'quantity' }))
  }
  if (price?.code === 'inventory.counted_since' || price?.code === 'inventory.opened_since') {
    return sent.filter((line) => line.code && line.code === price.productCode).map((line) => ({ key: line.key, field: 'productId' }))
  }
  return Object.keys(errors).flatMap((pointer) => {
    const found = /^\/lines\/(\d+)(?:\/(\w+))?/.exec(pointer)
    const line = found && counted[Number(found[1])]
    if (!line) return []
    const field = found[2] === 'quantity' || found[2] === 'countedQuantity' ? 'quantity' : found[2] === 'unitCost' ? 'unitCost' : 'productId'
    return [{ key: line.key, field }]
  })
}

/** A click on a listed fault goes to its field. */
export function focusCell(root: HTMLElement | null, { key, field }: StockCell) {
  const box = root?.querySelector<HTMLElement>(`tr[data-line="${key}"] [data-field="${field}"] :is(input, select, button)`)
  box?.focus()
  box?.scrollIntoView?.({ block: 'center', inline: 'nearest' })
}
