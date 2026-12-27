import type { InvoiceDetail, InvoiceInput, InvoiceLine } from '../sales/api'
import type { SeriesValue } from '../series/series'
import type { SeriesBook } from '../series/useSeries'
import { formatAmount, formatQuantity, type DisplayFormat } from '../i18n/format'
import { normalizeDecimal } from '../metadata/fields'

/** A typed money value on screen: never rounded, or what is read would not be what is sent. */
export function showTyped(wire: string, format: DisplayFormat): string {
  const { decimals } = format.money
  const rounds = decimals !== 'auto' && (wire.split('.')[1]?.length ?? 0) > decimals
  return rounds ? formatQuantity(wire, format) : formatAmount(wire, format)
}

/** One line as the form edits it: text the user typed, and the server's own line (amounts, unit, VAT) once the line was saved. */
export type LineDraft = {
  key: string
  productId: string
  productLabel: string
  quantity: string
  unitPrice: string
  discountPercent: string
  server: InvoiceLine | null
  /** The unit of a line with no invoice line behind it (an order's, or a fresh pick), and the product it belongs to. */
  stored?: { productId: string; unitCode: string } | null
  /** The last product chosen on this line: typing in the field clears `productId`, and this stays. */
  lastProductId?: string
  /** The list, date and product the price list was last asked about here and had no price for. */
  unlisted?: string
  /** The series of a product kept by series. */
  series?: SeriesValue
}

export type Draft = {
  customerId: string
  customerLabel: string
  warehouseId: string
  issueDate: string
  saleDate: string
  dueDate: string
  exemptionBasis: string
  comment: string
  /** '' when the document uses no price list. */
  priceListId: string
  lines: LineDraft[]
}

let counter = 0
export function newLineKey(): string {
  counter += 1
  return `line-${counter}`
}

export function blankLine(): LineDraft {
  return { key: newLineKey(), productId: '', productLabel: '', quantity: '1', unitPrice: '', discountPercent: '0', server: null }
}

/**
 * `today` is the company's; a form that opens before the server has answered it starts with empty dates. `warehouseId` is the
 * shop a member limited to one starts with.
 */
export function blankDraft(today = '', warehouseId = ''): Draft {
  return {
    customerId: '',
    customerLabel: '',
    warehouseId,
    issueDate: today,
    saleDate: today,
    dueDate: '',
    exemptionBasis: '',
    comment: '',
    priceListId: '',
    lines: [blankLine()],
  }
}

/** The form's values from a stored document. With `keepServer` false (Kopyala) the lines forget their ids and amounts. */
export function draftOf(detail: InvoiceDetail, keepServer = true): Draft {
  return {
    customerId: detail.customerId,
    customerLabel: detail.buyerName ?? '',
    warehouseId: detail.warehouseId,
    issueDate: keepServer ? detail.issueDate : '',
    saleDate: keepServer ? detail.saleDate : '',
    dueDate: keepServer ? (detail.dueDate ?? '') : '',
    exemptionBasis: detail.exemptionBasis ?? '',
    comment: detail.comment ?? '',
    priceListId: detail.priceListId ?? '',
    lines: detail.lines.map((line) => ({
      key: newLineKey(),
      productId: line.productId,
      lastProductId: line.productId,
      productLabel: line.productName ?? '',
      quantity: line.quantity,
      unitPrice: line.unitPrice,
      discountPercent: line.discountPercent,
      server: keepServer ? line : null,
      ...seriesOfLine(line),
      // A copy forgets the line but not its unit, so the form and the question can still say it.
      ...(!keepServer && line.unitCode ? { stored: { productId: line.productId, unitCode: line.unitCode } } : {}),
    })),
  }
}

/** The unit of the saved line or of the pick, and only while the line still names that product. */
export const unitOfLine = (line: LineDraft): string | null =>
  [line.server, line.stored].find((known) => known?.productId === line.productId)?.unitCode ?? null

/** A stored line's series; nothing for a line without one. */
export const seriesOfLine = (line: { characteristicId?: string | null; characteristic?: string | null }): { series?: SeriesValue } =>
  line.characteristicId ? { series: { id: line.characteristicId, name: line.characteristic ?? '' } } : {}

/** A line nobody has touched: it is not saved and not asked for. */
export function isBlankLine(line: LineDraft): boolean {
  return (
    line.productId === '' &&
    line.unitPrice.trim() === '' &&
    ['', '1'].includes(line.quantity.trim()) &&
    ['', '0'].includes(line.discountPercent.trim())
  )
}

/** A required value the draft lacks; `line` is the number the table shows. */
export type Missing = {
  field: 'customer' | 'warehouse' | 'issueDate' | 'saleDate' | 'lines' | 'product' | 'quantity' | 'price' | 'series'
  line?: number
}

export function missingFields(draft: Draft, book?: SeriesBook): Missing[] {
  const missing: Missing[] = []
  if (!draft.customerId) missing.push({ field: 'customer' })
  if (!draft.warehouseId) missing.push({ field: 'warehouse' })
  if (!draft.issueDate) missing.push({ field: 'issueDate' })
  if (!draft.saleDate) missing.push({ field: 'saleDate' })
  if (draft.lines.every(isBlankLine)) missing.push({ field: 'lines' })
  draft.lines.forEach((line, index) => {
    if (isBlankLine(line)) return
    if (!line.productId) missing.push({ field: 'product', line: index + 1 })
    if (book?.get(line.productId) && !line.series?.id) missing.push({ field: 'series', line: index + 1 })
    if (!line.quantity.trim()) missing.push({ field: 'quantity', line: index + 1 })
    if (!line.unitPrice.trim()) missing.push({ field: 'price', line: index + 1 })
  })
  return missing
}

/** What the form saves: decimals as strings with a dot ("12,5" becomes "12.5"), blank lines dropped, never a JSON number. */
export function inputOf(draft: Draft, version?: number, book?: SeriesBook): InvoiceInput {
  const lines = draft.lines
    .filter((line) => !isBlankLine(line))
    .map((line) => ({
      productId: line.productId,
      quantity: normalizeDecimal(line.quantity.trim()),
      unitPrice: normalizeDecimal(line.unitPrice.trim()),
      discountPercent: normalizeDecimal(line.discountPercent.trim() || '0'),
      // A product known to be kept by no series sends none, so a mark taken off since does not block the save.
      ...(line.series?.id && book?.get(line.productId) !== null ? { characteristicId: line.series.id } : {}),
    }))
  return {
    customerId: draft.customerId,
    issueDate: draft.issueDate,
    saleDate: draft.saleDate,
    warehouseId: draft.warehouseId,
    dueDate: draft.dueDate || null,
    exemptionBasis: draft.exemptionBasis.trim() || null,
    ...(draft.comment.trim() ? { comment: draft.comment.trim() } : {}),
    lines,
    ...(version === undefined ? {} : { version }),
    // Last, so the saved text can have its list set without the rest being written again (`withPriceList`).
    ...(draft.priceListId ? { priceListId: draft.priceListId } : {}),
  }
}

/** A comparable text of the editable values: the form has changes when it differs from the one taken at the last save. */
export function snapshot(draft: Draft): string {
  return JSON.stringify(inputOf(draft))
}

/**
 * A saved form's text with the warehouse and the customer filled where it had none, so a new form that starts with its shop and
 * the shop's buyer does not count as changed. `customerOf` answers for the warehouse the text ends with.
 */
export function withShop(saved: string, warehouseId: string, customerOf: (warehouseId: string) => string | undefined): string {
  const form = JSON.parse(saved) as { customerId: string; warehouseId: string }
  form.warehouseId ||= warehouseId
  form.customerId ||= customerOf(form.warehouseId) ?? ''
  return JSON.stringify(form)
}
