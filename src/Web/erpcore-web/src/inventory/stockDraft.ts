import { newLineKey } from '../documents/draft'
import { trimZeros } from '../i18n/format'
import { normalizeDecimal } from '../metadata/fields'
import { NO_SERIES, type SeriesValue } from '../series/series'
import type { StockDraft, StockDraftInput } from './api'

export type LineDraft = {
  key: string
  productId: string
  productLabel: string
  quantity: string
  unitCost: string
  /** Said by the product's picker. */
  unit?: string
  code?: string
  /** Only on a line of a product kept by series. */
  series: SeriesValue
  /** The stored line's id, and the state of its goods, on a line of a saved draft. */
  id?: string
  stateId?: string
  /** The stored line has a cost that this user may not see: it stays as it is until another is typed. */
  costKept?: boolean
  /** The same line, also while another cost is typed: emptied again, it keeps the stored one. */
  costHidden?: boolean
}

export type Choice = { id: string; label: string }

export const NONE: Choice = { id: '', label: '' }

/** What a save stores of the form, besides a receipt's date: the form tracks that itself. */
export type StockFields = {
  warehouse: Choice
  target: Choice
  supplier: Choice
  supplierNumber: string
  comment: string
  lines: LineDraft[]
}

export const blankLine = (): LineDraft => ({
  key: newLineKey(),
  productId: '',
  productLabel: '',
  quantity: '',
  unitCost: '',
  series: NO_SERIES,
})

/** A line nothing was typed into: a save leaves it out. */
export const isBlank = (line: LineDraft) => !line.productId && !line.quantity.trim() && !line.unitCost.trim()

/** The fields as a save would store them, so typing something and taking it back is no change. */
export const contentOf = ({ warehouse, target, supplier, supplierNumber, comment, lines }: StockFields) =>
  JSON.stringify([
    warehouse.id,
    target.id,
    supplier.id,
    supplierNumber.trim(),
    comment.trim(),
    lines
      .filter((line) => !isBlank(line))
      .map(({ productId, quantity, unitCost, series, costKept }) => [
        productId,
        normalizeDecimal(quantity.trim()),
        normalizeDecimal(unitCost.trim()),
        series.id || series.name.trim(),
        costKept === true,
      ]),
  ])

/** Whether the stored draft is what was sent. A cost this user may not see cannot be compared, so it counts as different. */
export function holds(stored: StockDraft, sent: StockDraftInput): boolean {
  const said = (draft: StockDraft | StockDraftInput) =>
    JSON.stringify([
      draft.warehouseId,
      draft.targetWarehouseId ?? null,
      draft.supplierId ?? null,
      draft.supplierDocumentNumber ?? null,
      draft.comment ?? null,
      draft.lines.map((line) => [
        line.productId,
        line.quantity === null ? null : trimZeros(line.quantity),
        line.unitCost == null ? null : trimZeros(line.unitCost),
        line.stateId ?? null,
        line.characteristicId ?? null,
        line.characteristic ?? null,
      ]),
    ])
  if (sent.documentDate && stored.savedOn !== sent.documentDate) return false
  return !stored.lines.some((line) => line.costTyped && line.unitCost == null) && said(stored) === said(sent)
}
