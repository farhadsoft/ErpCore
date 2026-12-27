import { ProblemError } from '../metadata/api'
import { isBlankLine, type Draft, type LineDraft } from './draft'

export type RefusedField = 'productId' | 'quantity' | 'unitPrice' | 'discountPercent' | 'characteristicId'

const LINE_POINTER = /^\/lines\/(\d+)\/(productId|quantity|unitPrice|discountPercent|characteristicId)$/
const FIELD_ORDER: RefusedField[] = ['productId', 'characteristicId', 'quantity', 'unitPrice', 'discountPercent']

export type RefusedCell = Exclude<Refused, { field: 'date' }>

/** What a refusal points at on screen: the document's date, or one field of a line with the number the table shows for it. */
export type Refused = { field: 'date' } | { field: RefusedField; key: string; line: number }

/**
 * Where a refusal points, for the form as `sent`. The server counts only the lines it was sent (blank rows are not), so the
 * pointer is mapped back to its row by the line's key.
 */
export function refusedAt(cause: unknown, sent: Draft): Refused | null {
  if (!(cause instanceof ProblemError)) return null
  const lines = sent.lines.filter((line) => !isBlankLine(line))
  for (const pointer of Object.keys(cause.errors)) {
    if (pointer === '/orderDate' || pointer === '/issueDate') return { field: 'date' }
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
    if (one.field === 'date') return before.issueDate === after.issueDate
    const was = before.lines.find((line) => line.key === one.key)
    const now = after.lines.find((line) => line.key === one.key)
    return was !== undefined && now !== undefined && marked(was, one.field) === marked(now, one.field)
  })
}

/** The line number for the top message, when the refusal points at a line. */
export function refusedLine(refused: Refused | null): number | undefined {
  return refused && refused.field !== 'date' ? refused.line : undefined
}
