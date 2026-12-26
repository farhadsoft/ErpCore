import { ProblemError } from '../metadata/api'
import { isBlankLine, type Draft } from './draft'

export type RefusedField = 'productId' | 'quantity' | 'unitPrice' | 'discountPercent' | 'characteristicId'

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
    const match = /^\/lines\/(\d+)\/(productId|quantity|unitPrice|discountPercent|characteristicId)$/.exec(pointer)
    const line = match && lines[Number(match[1])]
    if (line) return { field: match[2] as RefusedField, key: line.key, line: sent.lines.indexOf(line) + 1 }
  }
  return null
}

/** The line number for the top message, when the refusal points at a line. */
export function refusedLine(refused: Refused | null): number | undefined {
  return refused && refused.field !== 'date' ? refused.line : undefined
}
