import { oneShort, ProblemError, type PriceFacts, type StockShortage } from '../metadata/api'
import { seriesKey } from '../series/series'

/** One field of one line, found again by the line's key: rows are added and removed, so a number would not do. */
export type StockCell = {
  key: string
  field: 'productId' | 'quantity' | 'unitCost' | 'series'
  /** This line's own refusal, when the server lists several lines each with its own facts. */
  own?: ProblemError
}

type Row = { key: string; productId: string; code?: string | null; series: { name: string } }

/**
 * The lines a refusal speaks of (decision 174: the message names the row): those its field pointers name, those holding the
 * short product, or those holding the product already counted or opened on the date. `sent` is what was sent, in its order;
 * an action that sends no lines passes `counted`, the same lines in the server's order, which its pointers count.
 */
export function refusedRows(cause: unknown, sent: readonly Row[], counted: readonly Row[] = sent): StockCell[] {
  if (!(cause instanceof ProblemError)) return []
  const { errors, shortage, price } = cause
  const covering = (facts: PriceFacts) =>
    new ProblemError(cause.status, cause.message, facts.code, {}, undefined, {}, undefined, undefined, facts)
  const holding = (short: StockShortage) => {
    const at = short.line === undefined ? undefined : counted[short.line]
    if (at) return [at]
    const held = sent.filter((line) => line.productId === short.productId)
    const series = short.characteristic
    const narrowed = series ? held.filter((line) => seriesKey(line.series.name) === seriesKey(series)) : []
    return narrowed.length > 0 ? narrowed : held
  }
  if (shortage?.all) {
    return shortage.all.flatMap((short) =>
      holding(short).map((line): StockCell => ({ key: line.key, field: 'quantity', own: oneShort(cause, short) })),
    )
  }
  if (shortage && Object.keys(errors).length === 0) {
    return holding(shortage).map((line) => ({ key: line.key, field: 'quantity' }))
  }
  if (price?.code === 'inventory.counted_since' || price?.code === 'inventory.opened_since') {
    if (price.covered) {
      return price.covered.flatMap(({ line, price: facts }): StockCell[] => {
        const at = counted[line]
        return at ? [{ key: at.key, field: 'productId', own: covering(facts) }] : []
      })
    }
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
  const row = `tr[data-line="${key}"]`
  // A count line that names its product as text has no box there: its first box is the nearest.
  const box =
    root?.querySelector<HTMLElement>(`${row} [data-field="${field}"] :is(input, select, button)`) ??
    root?.querySelector<HTMLElement>(`${row} input`)
  box?.focus()
  box?.scrollIntoView?.({ block: 'center', inline: 'nearest' })
}
