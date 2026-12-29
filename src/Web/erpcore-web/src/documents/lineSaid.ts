import type { IntlShape } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import type { Said } from '../i18n/useProblemTitle'
import { onePrice, priceLines, ProblemError } from '../metadata/api'
import { isBlankLine, type Draft } from './draft'
import { refusedCells, type Refused, type RefusedCell } from './refusedAt'

/** The codes that refuse a value as typed: the sentence says what was typed and what is allowed. */
const BAD_VALUE = new Set(['sales.lines_invalid', 'sales.amount_format'])

const VALUE_WORDS = {
  quantity: 'lineRefusal.quantity',
  unitPrice: 'lineRefusal.unitPrice',
  discountPercent: 'lineRefusal.discountPercent',
} satisfies Record<string, MessageKey>

/**
 * What a refusal that points at a line says about it (decision 174): the value that was typed where the value is the fault, and the
 * line's product in front of a sentence that does not name it.
 */
export function lineSaid(intl: IntlShape, said: Said, cause: unknown, refused: Refused | null, sent: Draft): Said {
  if (!refused || !('key' in refused)) return said
  const line = sent.lines.find((row) => row.key === refused.key)
  if (!line) return said
  const field = refused.field
  const typed =
    cause instanceof ProblemError && BAD_VALUE.has(cause.code ?? '') &&
    (field === 'quantity' || field === 'unitPrice' || field === 'discountPercent')
      ? intl.formatMessage(message(VALUE_WORDS[field]), { typed: line[field].slice(0, 40) })
      : undefined
  const text = typed ?? said.text
  const name = line.productLabel
  if (!name || text.includes(name)) return { ...said, text }
  const product = line.series?.name
    ? intl.formatMessage(message('series.ofProduct'), { product: name, series: line.series.name })
    : name
  return { ...said, text: intl.formatMessage(message('lineRefusal.named'), { product, reason: text }) }
}

/** One sentence for each wrong field, when a refusal points at several: which line, which product, what was typed. */
export function lineItems(intl: IntlShape, said: Said, cause: unknown, cells: RefusedCell[], sent: Draft): string[] {
  return cells.map((cell) => {
    // A refusal for wrong values may point at a retired product too, which has its own words.
    const own =
      cell.field === 'productId' ? { ...said, text: intl.formatMessage(message('refusal.sales.product_invalid')) } : said
    const reason = lineSaid(intl, own, cause, cell, sent).text
    return intl.formatMessage(message('lineRefusal.item'), { line: cell.line, reason })
  })
}

/**
 * Each line refused for its price under its number in the table, with the field a click on it goes to; null when the refusal lists
 * no lines. The server counts the lines it was sent, blank ones not.
 */
export function priceItems(
  intl: IntlShape,
  reason: (cause: unknown) => Said,
  cause: unknown,
  sent: Draft,
): { item: string; cell: RefusedCell }[] | null {
  const all = priceLines(cause)
  if (!all || !(cause instanceof ProblemError)) return null
  const rows = sent.lines.filter((row) => !isBlankLine(row))
  const items = refusedCells(cause, sent).flatMap((cell) => {
    const fault = all.find(({ line }) => rows[line]?.key === cell.key)
    if (!fault) return []
    const said = lineSaid(intl, reason(onePrice(cause, fault.price)), cause, cell, sent).text
    return [{ item: intl.formatMessage(message('lineRefusal.item'), { line: cell.line, reason: said }), cell }]
  })
  return items.length === all.length ? items : null
}
