import type { IntlShape } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import type { Said } from '../i18n/useProblemTitle'
import { onePrice, priceLines, ProblemError } from '../metadata/api'
import { isBlankLine, type Draft } from './draft'
import { refusedAt, refusedCells, type Refused, type RefusedCell } from './refusedAt'
import { unstorable } from './storable'

/** The codes that refuse a value as typed: the sentence says what was typed and what is allowed. */
const BAD_VALUE = new Set(['sales.lines_invalid', 'sales.amount_format'])

const VALUE_WORDS = {
  quantity: 'lineRefusal.quantity',
  unitPrice: 'lineRefusal.unitPrice',
  discountPercent: 'lineRefusal.discountPercent',
} satisfies Record<string, MessageKey>

/** The words about a refused value: too large or too fine a number is above 0, so it has its own. */
function valueWords(field: keyof typeof VALUE_WORDS, typed: string): MessageKey {
  const why = field === 'discountPercent' ? null : unstorable(typed)
  if (why === 'large') return field === 'quantity' ? 'lineRefusal.quantityTooLarge' : 'lineRefusal.unitPriceTooLarge'
  return why === 'fine' && field === 'quantity' ? 'lineRefusal.quantityDecimals' : VALUE_WORDS[field]
}

/**
 * What a refusal that points at a line says about it (decision 174): the value that was typed where the value is the fault, and the
 * line's product in front of a sentence that does not name it.
 */
export function lineSaid(intl: IntlShape, said: Said, cause: unknown, refused: Refused | null, sent: Draft, bare = false): Said {
  if (!refused || !('key' in refused)) return said
  const line = sent.lines.find((row) => row.key === refused.key)
  if (!line) return said
  const field = refused.field
  const typed =
    cause instanceof ProblemError && BAD_VALUE.has(cause.code ?? '') &&
    (field === 'quantity' || field === 'unitPrice' || field === 'discountPercent')
      ? intl.formatMessage(message(valueWords(field, line[field])), { typed: line[field].slice(0, 40) })
      : undefined
  // In the box the field's name already stands in front of the sentence, so the words about the value drop theirs.
  const text = (bare ? typed?.slice(typed.indexOf(': ') + 2) : typed) ?? said.text
  const name = line.productLabel
  if (!name || text.includes(name)) return { ...said, text }
  const product = line.series?.name
    ? intl.formatMessage(message('series.ofProduct'), { product: name, series: line.series.name })
    : name
  return { ...said, text: intl.formatMessage(message('lineRefusal.named'), { product, reason: text }) }
}

/** What a refusal that points at several fields says of one of them. */
function cellSaid(intl: IntlShape, said: Said, cause: unknown, cell: RefusedCell, sent: Draft, bare = false): string {
  // A refusal for wrong values may point at a retired product too, which has its own words.
  const own = cell.field === 'productId' ? { ...said, text: intl.formatMessage(message('refusal.sales.product_invalid')) } : said
  return lineSaid(intl, own, cause, cell, sent, bare).text
}

/** One sentence for each wrong field, when a refusal points at several: which line, which product, what was typed. */
export function lineItems(intl: IntlShape, said: Said, cause: unknown, cells: RefusedCell[], sent: Draft): string[] {
  return cells.map((cell) =>
    intl.formatMessage(message('lineRefusal.item'), { line: cell.line, reason: cellSaid(intl, said, cause, cell, sent) }),
  )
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
): { item: string; reason: string; cell: RefusedCell }[] | null {
  const all = priceLines(cause)
  if (!all || !(cause instanceof ProblemError)) return null
  const rows = sent.lines.filter((row) => !isBlankLine(row))
  const items = refusedCells(cause, sent).flatMap((cell) => {
    const fault = all.find(({ line }) => rows[line]?.key === cell.key)
    if (!fault) return []
    const said = lineSaid(intl, reason(onePrice(cause, fault.price)), cause, cell, sent).text
    return [{ item: intl.formatMessage(message('lineRefusal.item'), { line: cell.line, reason: said }), reason: said, cell }]
  })
  return items.length === all.length ? items : null
}

/**
 * The fields a refusal points at, each with what it says of that field (decision 174: all at once); none when it points at no
 * field, and then it stays in the form's message. `said` is the refusal in the form's words.
 */
export function fieldFaults(
  intl: IntlShape,
  reason: (cause: unknown) => Said,
  cause: unknown,
  sent: Draft,
  said: Said = reason(cause),
): Refused[] {
  // A short stock is not a field filled in wrong, and overtaken credit lines keep their window (the drawing of GH #822).
  if (cause instanceof ProblemError && (cause.staleLines || cause.code === 'inventory.insufficient_stock')) return []
  const listed = priceItems(intl, reason, cause, sent)
  if (listed) return listed.map((entry) => ({ ...entry.cell, said: entry.reason }))
  // Another refusal with its own list of lines stays in its message: in the box each line would repeat the sentence above the list.
  if (said.items) return []
  const cells = refusedCells(cause, sent)
  if (cells.length > 1) return cells.map((cell) => ({ ...cell, said: cellSaid(intl, said, cause, cell, sent, true) }))
  const at = refusedAt(cause, sent)
  return at ? [{ ...at, said: lineSaid(intl, said, cause, at, sent, true).text }] : []
}
