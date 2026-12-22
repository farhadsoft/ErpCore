import type { InvoiceDetail, InvoiceInput, InvoiceLine } from '../sales/api'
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
  /** An order's line has no invoice line behind it: the unit the server named, for the product it named it for. */
  stored?: { productId: string; unitCode: string } | null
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

function pad(value: number): string {
  return String(value).padStart(2, '0')
}

/** Today as a wire date, from the device's calendar (no `Intl`). */
export function todayIso(now: Date = new Date()): string {
  return `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}`
}

export function blankDraft(): Draft {
  const today = todayIso()
  return {
    customerId: '',
    customerLabel: '',
    warehouseId: '',
    issueDate: today,
    saleDate: today,
    dueDate: '',
    exemptionBasis: '',
    comment: '',
    lines: [blankLine()],
  }
}

/** The form's values from a stored document. With `keepServer` false (Kopyala) the lines forget their ids and amounts. */
export function draftOf(detail: InvoiceDetail, keepServer = true): Draft {
  return {
    customerId: detail.customerId,
    customerLabel: detail.buyerName ?? '',
    warehouseId: detail.warehouseId,
    issueDate: keepServer ? detail.issueDate : todayIso(),
    saleDate: keepServer ? detail.saleDate : todayIso(),
    dueDate: keepServer ? (detail.dueDate ?? '') : '',
    exemptionBasis: detail.exemptionBasis ?? '',
    comment: detail.comment ?? '',
    lines: detail.lines.map((line) => ({
      key: newLineKey(),
      productId: line.productId,
      productLabel: line.productName ?? '',
      quantity: line.quantity,
      unitPrice: line.unitPrice,
      discountPercent: line.discountPercent,
      server: keepServer ? line : null,
    })),
  }
}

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
  field: 'customer' | 'warehouse' | 'issueDate' | 'saleDate' | 'lines' | 'product' | 'quantity' | 'price'
  line?: number
}

export function missingFields(draft: Draft): Missing[] {
  const missing: Missing[] = []
  if (!draft.customerId) missing.push({ field: 'customer' })
  if (!draft.warehouseId) missing.push({ field: 'warehouse' })
  if (!draft.issueDate) missing.push({ field: 'issueDate' })
  if (!draft.saleDate) missing.push({ field: 'saleDate' })
  if (draft.lines.every(isBlankLine)) missing.push({ field: 'lines' })
  draft.lines.forEach((line, index) => {
    if (isBlankLine(line)) return
    if (!line.productId) missing.push({ field: 'product', line: index + 1 })
    if (!line.quantity.trim()) missing.push({ field: 'quantity', line: index + 1 })
    if (!line.unitPrice.trim()) missing.push({ field: 'price', line: index + 1 })
  })
  return missing
}

/** What the form saves: decimals as strings with a dot ("12,5" becomes "12.5"), blank lines dropped, never a JSON number. */
export function inputOf(draft: Draft, version?: number): InvoiceInput {
  const lines = draft.lines
    .filter((line) => !isBlankLine(line))
    .map((line) => ({
      productId: line.productId,
      quantity: normalizeDecimal(line.quantity.trim()),
      unitPrice: normalizeDecimal(line.unitPrice.trim()),
      discountPercent: normalizeDecimal(line.discountPercent.trim() || '0'),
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
  }
}

/** A comparable text of the editable values: the form has changes when it differs from the one taken at the last save. */
export function snapshot(draft: Draft): string {
  return JSON.stringify(inputOf(draft))
}
