import type { IntlShape } from 'react-intl'
import { formatDate, type DisplayFormat } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { oneShort, oneUnit, ProblemError, type StockShortage, type UnitLine } from '../metadata/api'
import { quantityText } from '../reporting/quantityText'
import type { InvoiceDetail } from '../sales/api'
import { isBlankLine, unitOfLine, type Draft } from './draft'
import { fieldFaults, lineSaid, priceItems } from './lineSaid'
import { refusedAt, refusedLine, stockOf, type Refused, type RefusedCell } from './refusedAt'

/**
 * The next step for a short stock. A member who may not write stock cannot receive the goods, and must not be sent to another
 * warehouse for goods that are in this one (GH #1139).
 */
export const shortStockAdvice = (mayReceive: boolean): MessageKey =>
  mayReceive ? 'form.availability.next' : 'form.availability.next.noReceipt'

/** The row a shortage is about, when the refusal points at none and only one row holds those goods. */
function shortRow(cause: unknown, sent: Draft): Refused | null {
  const shortage = cause instanceof ProblemError ? cause.shortage : undefined
  if (!shortage?.productId) return null
  const rows = sent.lines.filter(
    (row) =>
      !isBlankLine(row) &&
      row.productId === shortage.productId &&
      (!shortage.characteristicId || row.series?.id === shortage.characteristicId),
  )
  return rows.length === 1 ? { field: 'quantity', key: rows[0].key, line: sent.lines.indexOf(rows[0]) + 1 } : null
}

/**
 * Each short line under its number in the table, in its own unit, with the field a click on it goes to; the server counts the lines
 * it was sent, blank ones not.
 */
function shortItems(
  intl: IntlShape,
  reason: (cause: unknown, unit?: string | null) => Said,
  cause: ProblemError,
  all: StockShortage[],
  sent: Draft,
): { item: string; reason: string; cell?: RefusedCell }[] {
  const lines = sent.lines.filter((row) => !isBlankLine(row))
  return all.map((short) => {
    const row = short.line === undefined ? undefined : lines[short.line]
    const said = reason(oneShort(cause, short), row && unitOfLine(row)).text
    if (!row) return { item: said, reason: said }
    const number = sent.lines.indexOf(row) + 1
    return {
      item: intl.formatMessage(message('lineRefusal.item'), { line: number, reason: said }),
      reason: said,
      cell: { field: 'quantity', key: row.key, line: number },
    }
  })
}

/** Each short line as a mark on its quantity, with the figures said under the line (ERPCO-966). `at` is what the refusal points at. */
export function shortCells(cause: unknown, sent: Draft, at: Refused | null): RefusedCell[] {
  const shortage = cause instanceof ProblemError ? cause.shortage : undefined
  if (!shortage) return []
  const lines = sent.lines.filter((row) => !isBlankLine(row))
  // One short line carries no number of its own: it is the one the refusal points at.
  const only = !shortage.all && at && 'key' in at && at.field === 'quantity' ? sent.lines.find((row) => row.key === at.key) : undefined
  const rowOf = (line: number | undefined) => (line === undefined ? only : lines[line])
  const all = shortage.all ?? [shortage]
  const keys = new Set(all.flatMap(({ line }) => rowOf(line)?.key ?? []))
  const marks = all.flatMap(({ line, available, requested, otherStates, characteristicId }) => {
    const row = rowOf(line)
    if (!row) return []
    const stock = stockOf(available, sent.lines, row, keys)
    const short = { available, requested, stock, ...(otherStates?.length && { otherStates }), ...(characteristicId && { series: true }) }
    return [{ field: 'quantity' as const, key: row.key, line: sent.lines.indexOf(row) + 1, short }]
  })
  // In the table's order, whatever order the server listed them in: the form goes to the first one.
  return marks.sort((a, b) => a.line - b.line)
}

/**
 * The short marks with words for the box at the top, for a press that also found something else wrong: the line's goods, what
 * is left of what was asked, and what to do (decision 174). Under its line each one still says it.
 */
export function withShortWords(
  intl: IntlShape,
  format: DisplayFormat,
  draft: Draft,
  marks: Refused[],
  mayReceive: boolean,
): Refused[] {
  return marks.map((mark) => {
    if (!('key' in mark) || !mark.short) return mark
    const line = draft.lines.find((row) => row.key === mark.key)
    if (!line) return mark
    const unit = unitOfLine(line)
    const { available, requested, series } = mark.short
    const some = Number(available) > 0
    const advice = series ? 'series.shortAdvice' : some ? shortStockAdvice(mayReceive) : 'form.availability.next.none'
    const found = intl.formatMessage(message(some ? 'form.line.short.some' : 'form.line.short.none'), {
      available: quantityText(intl, format, available, unit),
      requested: quantityText(intl, format, requested, unit),
    })
    const reason = `${found} ${intl.formatMessage(message(advice))}`
    return { ...mark, said: intl.formatMessage(message('lineRefusal.named'), { product: line.productLabel, reason }) }
  })
}

/** Each line whose product changed its unit, under its number in the table, with its quantity to go to. */
function unitItems(
  intl: IntlShape,
  reason: (cause: unknown) => Said,
  cause: ProblemError,
  all: UnitLine[],
  sent: Draft,
): { item: string; reason: string; cell?: RefusedCell }[] {
  const lines = sent.lines.filter((row) => !isBlankLine(row))
  return all.map((changed) => {
    const row = lines[changed.line]
    const number = row ? sent.lines.indexOf(row) + 1 : changed.line + 1
    const said = reason(oneUnit(cause, changed)).text
    return {
      item: intl.formatMessage(message('lineRefusal.item'), { line: number, reason: said }),
      reason: said,
      cell: row && { field: 'quantity', key: row.key, line: number },
    }
  })
}

/** Refusals after which the sale is not known to be a draft: it is posted, or its first post is still running. */
const MAY_BE_POSTED = ['sales.invoice_posted', 'sales.payment_not_allowed_on_posted', 'idempotency.in_progress']

/**
 * A sale the server refused to post stays a draft, and says so (ERPCO-801). A return says nothing of it, and neither does a
 * lost answer or a fault: then nothing is known.
 */
export function keptAsDraft(intl: IntlShape, said: Said, cause: unknown, kind: InvoiceDetail['kind']): Said {
  if (kind !== 'invoice' || !(cause instanceof ProblemError) || cause.status >= 500 || MAY_BE_POSTED.includes(cause.code ?? '')) return said
  const note = intl.formatMessage(message('form.keptAsDraft'))
  return { ...said, next: said.next ? `${note} ${said.next}` : note }
}

/**
 * A post refused because the books are closed names its document and says both ways out (decision 224): the closing date
 * moves back, or the document's date changes. A return draft cannot be changed, so its second way is a new credit note
 * (ERPCO-1070). `name` is what a goods receipt is called; a sale and a return pass none. A refusal that points at the date of
 * the money is about that, and is said as it was.
 */
export function closedNamed(
  intl: IntlShape,
  format: DisplayFormat,
  said: Said,
  cause: unknown,
  document: { name?: string; date: string; party?: string | null },
): Said {
  if (!(cause instanceof ProblemError) || Object.keys(cause.errors).some((pointer) => pointer.startsWith('/payment'))) return said
  if (cause.price?.code !== 'identity.period_closed' && cause.price?.code !== 'sales.credit_note_period_closed') return said
  const date = formatDate(document.date, format)
  const key = cause.price.code === 'sales.credit_note_period_closed' ? 'form.postClosed.return' : document.name ? 'form.postClosed' : 'form.postClosed.sale'
  const text = intl.formatMessage(message(key), {
    document: document.name,
    of: document.party ? `${date}, ${document.party}` : date,
    closed: formatDate(cause.price.closedUntil, format),
  })
  return { ...said, text }
}

/**
 * Why a sales document was not posted, as its form and its list both say it (GH #814): the sentence, with the line the refusal
 * points at and a shortage in that line's unit; the next step for a short stock; and apart from them what support needs.
 * `sent` is the document the server holds and `reason` words the failure itself. `refused` is where to mark the form; `itemCells`
 * is the field behind each listed item, in the list's order.
 */
export function postRefusal(
  intl: IntlShape,
  reason: (cause: unknown, unit?: string | null) => Said,
  cause: unknown,
  sent: Draft,
  mayReceive: boolean,
): { said: Said; refused: Refused | null; itemCells?: (RefusedCell | undefined)[]; faults: Refused[]; lead?: string } {
  // Overtaken lines are listed, each with its row: none of them may stand in front of the list's heading.
  const refused = cause instanceof ProblemError && cause.staleLines ? null : (refusedAt(cause, sent) ?? shortRow(cause, sent))
  const line = refusedLine(refused)
  // A shortage counts in the unit of the line that is short.
  const lacked = cause instanceof ProblemError ? cause.shortage?.productId : undefined
  const short = sent.lines.find((row) => row.productId === lacked)
  const several = cause instanceof ProblemError && cause.shortage?.all ? shortItems(intl, reason, cause, cause.shortage.all, sent) : null
  const units = cause instanceof ProblemError && cause.unitLines && cause.unitLines.length > 1 ? unitItems(intl, reason, cause, cause.unitLines, sent) : null
  const listed = several ?? units ?? priceItems(intl, reason, cause, sent)
  // With several wrong lines each says its own number and product, so the sentence above them names no line.
  const worded = listed
    ? { ...reason(cause), items: listed.map(({ item }) => item) }
    : lineSaid(intl, reason(cause, short && unitOfLine(short)), cause, refused, sent)
  const failed = inSentence(worded, (said) =>
    intl.formatMessage(message(listed || line === undefined ? 'form.postError' : 'form.postError.line'), { reason: said, line }),
  )
  const lacking = cause instanceof ProblemError && cause.code === 'inventory.insufficient_stock'
  // Another series of the same goods may have enough, so the advice for a short series is another line, not a receipt.
  const shortage = cause instanceof ProblemError ? cause.shortage : undefined
  // With nothing left a smaller quantity helps nothing: the line goes, or the warehouse was the wrong one.
  const noneLeft = shortage !== undefined && (shortage.all ?? [shortage]).every(({ available }) => Number(available) <= 0)
  const advice = shortage?.characteristicId ? 'series.shortAdvice' : noneLeft ? 'form.availability.next.none' : shortStockAdvice(mayReceive)
  // A field the refusal points at goes to the box at the top of the form, with what is said of it. A list of short lines or of
  // changed units already has a sentence and a field for each; fieldFaults words the rest.
  const faults =
    !lacking && units
      ? units.flatMap(({ cell, reason: own }) => (cell ? [{ ...cell, said: own }] : []))
      : fieldFaults(intl, reason, cause, sent)
  return {
    said: lacking ? { ...failed, next: intl.formatMessage(message(advice)) } : failed,
    refused,
    itemCells: listed?.map(({ cell }) => cell),
    faults,
    // What to do about several changed units is said once above their list: the box says it under its lines.
    lead: units ? reason(cause).text : undefined,
  }
}
