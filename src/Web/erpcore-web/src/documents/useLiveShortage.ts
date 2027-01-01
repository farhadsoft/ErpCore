import { useEffect, useEffectEvent } from 'react'
import { normalizeDecimal } from '../metadata/fields'
import { liveShortage, type InvoiceInput } from '../sales/api'
import type { SeriesBook } from '../series/useSeries'
import type { Draft } from './draft'
import { shortCells } from './postRefusal'
import { refusedAt, type RefusedCell } from './refusedAt'

const CHECK_DELAY = 300
// The check counts goods only; the server does not look the customer up, but the body needs an id.
const NOBODY = '00000000-0000-0000-0000-000000000000'

/** The goods the sale takes as it stands, and which line of the form each one is; null when there is nothing to ask about. */
function requestOf(draft: Draft, book: SeriesBook): { body: InvoiceInput; keys: string[] } | null {
  const lines = draft.lines.filter(
    (line) =>
      line.productId &&
      Number(normalizeDecimal(line.quantity.trim())) > 0 &&
      // Goods kept by series leave from one of them: until it is chosen there is nothing to count.
      !(book.get(line.productId) && !line.series?.id),
  )
  if (!draft.warehouseId || !draft.issueDate || lines.length === 0) return null
  return {
    keys: lines.map((line) => line.key),
    body: {
      customerId: draft.customerId || NOBODY,
      warehouseId: draft.warehouseId,
      issueDate: draft.issueDate,
      saleDate: draft.saleDate || draft.issueDate,
      dueDate: null,
      exemptionBasis: null,
      // A price changes nothing here, so typing one asks nothing again.
      lines: lines.map((line) => ({
        productId: line.productId,
        quantity: normalizeDecimal(line.quantity.trim()),
        unitPrice: '0',
        discountPercent: '0',
        ...(line.series?.id ? { characteristicId: line.series.id } : {}),
      })),
    },
  }
}

/**
 * Asks, as the sale is typed, whether its goods are in stock, so a short line says it before the post is pressed (ERPCO-993).
 * `answer` gets the short lines of the form as it still stands; posting checks again.
 */
export function useLiveShortage(draft: Draft, on: boolean, book: SeriesBook, answer: (shorts: RefusedCell[]) => void) {
  const request = on ? requestOf(draft, book) : null
  // The object is new on every render, so the effect follows the body and the line keys as text.
  const asked = request ? JSON.stringify(request) : null
  const answered = useEffectEvent((keys: string[], cause: Awaited<ReturnType<typeof liveShortage>>) => {
    if (cause === undefined) return
    // The server counts the lines it was sent; the form's own numbers are put back on them.
    const sent = { ...draft, lines: keys.flatMap((key) => draft.lines.filter((line) => line.key === key)) }
    answer(
      shortCells(cause, sent, refusedAt(cause, sent)).map((cell) => ({
        ...cell,
        line: draft.lines.findIndex((line) => line.key === cell.key) + 1,
      })),
    )
  })

  useEffect(() => {
    if (!asked) return
    const { body, keys } = JSON.parse(asked) as NonNullable<ReturnType<typeof requestOf>>
    const abort = new AbortController()
    const timer = setTimeout(() => {
      void liveShortage(body, abort.signal).then((cause) => {
        if (!abort.signal.aborted) answered(keys, cause)
      })
    }, CHECK_DELAY)
    return () => {
      clearTimeout(timer)
      abort.abort()
    }
  }, [asked])
}
