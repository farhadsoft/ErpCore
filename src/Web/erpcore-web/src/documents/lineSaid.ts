import type { IntlShape } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import type { Said } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import type { Draft } from './draft'
import type { Refused, RefusedCell } from './refusedAt'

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
  if (!refused || refused.field === 'date') return said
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
