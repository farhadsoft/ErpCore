import { ProblemError } from '../metadata/api'
import { isBlankLine, type Draft, type LineDraft } from './draft'

export type RefusedField = 'productId' | 'quantity' | 'unitPrice' | 'discountPercent' | 'characteristicId'

const LINE_POINTER = /^\/lines\/(\d+)\/(productId|quantity|unitPrice|discountPercent|characteristicId)$/
const FIELD_ORDER: RefusedField[] = ['productId', 'characteristicId', 'quantity', 'unitPrice', 'discountPercent']

export type RefusedCell = Extract<Refused, { key: string }>

/** What a short line has and was asked for, as the wire's decimal strings; said under the line (ERPCO-966). */
export type ShortFigures = { available: string; requested: string }

/** A field above or beside the lines; `date` is the document's own. */
export type HeaderField = 'date' | 'saleDate' | 'exemptionBasis' | 'priceList'

/** What a refusal points at on screen: a field of the document, or one field of a line with the number the table shows for it. */
export type Refused = ({ field: HeaderField } | { field: RefusedField; key: string; line: number; short?: ShortFigures }) & {
  /** What the server said of this field, for the box at the top of the form (GH #822). */
  said?: string
}

const HEADER_POINTERS: Record<string, HeaderField> = {
  '/orderDate': 'date',
  '/issueDate': 'date',
  '/saleDate': 'saleDate',
  '/exemptionBasis': 'exemptionBasis',
  '/priceListId': 'priceList',
}

/** The draft's value each of those marks is on. */
const HEADER_VALUES = { date: 'issueDate', saleDate: 'saleDate', exemptionBasis: 'exemptionBasis', priceList: 'priceListId' } as const

/**
 * Where a refusal points, for the form as `sent`. The server counts only the lines it was sent (blank rows are not), so the
 * pointer is mapped back to its row by the line's key.
 */
export function refusedAt(cause: unknown, sent: Draft): Refused | null {
  if (!(cause instanceof ProblemError)) return null
  const lines = sent.lines.filter((line) => !isBlankLine(line))
  for (const pointer of Object.keys(cause.errors)) {
    if (Object.hasOwn(HEADER_POINTERS, pointer)) return { field: HEADER_POINTERS[pointer] }
    const match = LINE_POINTER.exec(pointer)
    const line = match && lines[Number(match[1])]
    if (line) return { field: match[2] as RefusedField, key: line.key, line: sent.lines.indexOf(line) + 1 }
  }
  return null
}

/** Every line field a refusal points at, in the order the table shows them (decision 174: all faults at once). */
export function refusedCells(cause: unknown, sent: Draft): RefusedCell[] {
  if (!(cause instanceof ProblemError)) return []
  const lines = sent.lines.filter((line) => !isBlankLine(line))
  return Object.keys(cause.errors)
    .flatMap((pointer) => {
      const match = LINE_POINTER.exec(pointer)
      const line = match && lines[Number(match[1])]
      return line ? [{ field: match[2] as RefusedField, key: line.key, line: sent.lines.indexOf(line) + 1 }] : []
    })
    .sort((a, b) => a.line - b.line || FIELD_ORDER.indexOf(a.field) - FIELD_ORDER.indexOf(b.field))
}

/** What a mark is on. The server's `characteristicId` is the line's series here, which belongs to its product. */
const marked = (line: LineDraft, field: RefusedField) =>
  field === 'characteristicId' ? JSON.stringify([line.productId, line.series]) : line[field]

/** The marks that still stand after an edit: one goes when the value it is on changes, or its row does. */
export function stillRefused(refused: Refused[], before: Draft, after: Draft): Refused[] {
  return refused.filter((one) => {
    if (!('key' in one)) return before[HEADER_VALUES[one.field]] === after[HEADER_VALUES[one.field]]
    const was = before.lines.find((line) => line.key === one.key)
    const now = after.lines.find((line) => line.key === one.key)
    if (was === undefined || now === undefined || marked(was, one.field) !== marked(now, one.field)) return false
    // The short words are about these goods in this warehouse: another of either makes them stale.
    return !one.short || (before.warehouseId === after.warehouseId && was.productId === now.productId && was.series?.id === now.series?.id)
  })
}

/** The line number for the top message, when the refusal points at a line. */
export function refusedLine(refused: Refused | null): number | undefined {
  return refused && 'key' in refused ? refused.line : undefined
}
