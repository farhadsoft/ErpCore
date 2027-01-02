import { apiFetch } from '../auth/apiFetch'
import { saveBlob, serverFileName } from '../download'
import type { LeftOutRows } from '../import/LeftOut'
import { choiceQuery, lookAtFile, type FileChoice, type ImportLook } from '../import/match'
import { ProblemError, readProblem } from '../metadata/api'
import { LOAD_TIMEOUT_MS, withTimeout } from './api'

/* Opening stock from a file (ERPCO-511): the template, the check that writes nothing, and the load. */

export type OpeningRowError = {
  /** The column's name (`warehouse`, `code`, `quantity`, `unitCost`), where the fault is one cell's. */
  field?: string | null
  /** The column's place in the file, counted from 1. */
  column?: number | null
  code: string
  message: string
  /** The rows that repeat one another. */
  rows?: number[] | null
  /** The start of what the cell holds; left out where there is nothing, or the reader may not see it. */
  typed?: string | null
  /** The company's codes that an unknown one may be: a spreadsheet drops the zeros a code starts with. */
  meant?: string[] | null
  /** The warehouses a row may name instead of the one it wrote, each as its code and name. */
  warehouses?: string[] | null
}

/**
 * What a load does with a row. The file means the start of its date and only file − book is booked: `new` is added, `existing` and
 * `empty` are skipped, `invalid` refuses the whole file, and the rest are not booked: they are listed, to be counted.
 */
export type OpeningOutcome =
  | 'new'
  | 'existing'
  | 'empty'
  | 'invalid'
  | 'not_received'
  | 'more'
  | 'below_zero'
  | 'counted'
  | 'later_opening'
  | 'no_cost'
  // A row that names a series, of a product the book holds without one.
  | 'no_value'

/** A server that does not show costs to this user leaves every cost out. */
export type OpeningRow = {
  row: number
  outcome: OpeningOutcome
  warehouseCode?: string | null
  productCode?: string | null
  productName?: string | null
  /** The series as the file writes it. */
  characteristic?: string | null
  /** Only on a row the load would create that series for. */
  newCharacteristic?: boolean
  quantity?: string | null
  unitCost?: string
  totalCost?: string
  rounded: boolean
  documentNumber?: string | null
  errors: OpeningRowError[]
  /** The book at the date, what the load adds, and what moved on or after the date; null on a row that is wrong by itself. */
  book?: string | null
  toAdd?: string | null
  movedSince?: string | null
  /** Said of a row the book holds already, when the file's cost is not the book's. */
  costDiffers?: boolean
  /** The latest live opening that holds this product here, on a row that will be added to it. */
  priorOpening?: { date: string; documentId: string; documentNumber?: string | null }
}

/**
 * A row to load whose series has no letter and no digit, such as "?": another program writes it where the batch is not known.
 * It loads as written, so the screen only warns. A row refused for its series has that to say instead.
 */
export const isSeriesWithoutName = (row: OpeningRow) =>
  !!row.characteristic &&
  !/[\p{L}\p{N}]/u.test(row.characteristic) &&
  (row.outcome === 'new' || (row.outcome === 'invalid' && !row.errors.some((error) => error.field === 'characteristic')))

export type OpeningCounts = {
  total: number
  new: number
  existing: number
  empty: number
  invalid: number
  rounded: number
  notBooked: number
}

export type OpeningWarehouseTotals = {
  id: string
  code: string
  name: string
  lineCount: number
  totalCost?: string
  existingLineCount: number
  /** The file's cost of those rows, not the book's: it is not shown. */
  existingTotalCost?: string
  fileQuantity: string
  bookQuantity: string
  addQuantity: string
  movedSinceQuantity: string
}

/** A product the book holds in a warehouse of the file at the date, and the file does not name. */
export type OpeningUnnamed = {
  warehouseCode: string
  productCode?: string | null
  productName?: string | null
  characteristic?: string | null
  quantity: string
}

export type OpeningPreview = {
  asOf: string
  currency: string
  counts: OpeningCounts
  warehouses: OpeningWarehouseTotals[]
  rows: OpeningRow[]
  /** The first of them; `notInFileCount` is how many there are. */
  notInFile: OpeningUnnamed[]
  notInFileCount: number
} & LeftOutRows

export type OpeningDocumentSummary = {
  id: string
  number: string
  warehouseId: string
  warehouseCode: string
  lineCount: number
  totalCost?: string
}

export type OpeningLoad = {
  asOf: string
  currency: string
  counts: OpeningCounts
  documents: OpeningDocumentSummary[]
  totalCost?: string
}

/** One wrong column name of a file; `column` is null when the column is not there at all. */
export type HeaderProblem = { column?: number | null; header?: string | null; field?: string | null; problem: string }

/** A refused file, with what its problem body says about the file: `ProblemError` carries nothing else of a body. */
export class FileRefusal extends ProblemError {
  readonly columns: HeaderProblem[]
  /** Which of the file's bounds was passed, and the bound. */
  readonly bound: { name: string; max: number } | null

  constructor(problem: ProblemError, body: { columns?: unknown; limit?: unknown; max?: unknown } | null) {
    super(problem.status, problem.message, problem.code, problem.errors, undefined, {}, undefined, problem.traceId, problem.price)
    this.columns = Array.isArray(body?.columns) ? (body.columns as HeaderProblem[]) : []
    this.bound = typeof body?.limit === 'string' && typeof body.max === 'number' ? { name: body.limit, max: body.max } : null
  }
}

export async function readAnswer<T>(response: Response): Promise<T> {
  if (response.ok) return (await response.json()) as T
  const body = (await response.clone().json().catch(() => null)) as ConstructorParameters<typeof FileRefusal>[1]
  throw new FileRefusal(await readProblem(response), body)
}

/** A chosen file as it is sent: its bytes are read once, so the load sends what was checked. */
export type OpeningUpload = { bytes: ArrayBuffer; type: string }

const PATH = '/api/inventory/opening-stock/import'

/** The goods a filled template would have, and in how many files. */
export type OpeningGoodsCount = { goods: number; rowsPerFile: number; files: number }

/** Which filled template: the warehouse its rows are about, and which of the files. */
export type FilledTemplate = { warehouseId: string; part: number }

export async function countOpeningGoods(abort: AbortSignal): Promise<OpeningGoodsCount> {
  const response = await apiFetch(`${PATH}/goods`, { signal: abort })
  if (!response.ok) throw await readProblem(response)
  return (await response.json()) as OpeningGoodsCount
}

export async function downloadOpeningTemplate(language: string, filled?: FilledTemplate): Promise<void> {
  const query = new URLSearchParams({ language, ...(filled && { warehouseId: filled.warehouseId, part: String(filled.part) }) })
  const response = await apiFetch(`${PATH}/template?${query}`)
  if (!response.ok) throw await readProblem(response)
  saveBlob(await response.blob(), serverFileName(response.headers.get('Content-Disposition')) ?? 'opening-stock.xlsx')
}

export function lookOpeningFile(upload: OpeningUpload, language: string, abort?: AbortSignal, choice?: FileChoice): Promise<ImportLook> {
  return lookAtFile(`${PATH}/columns`, upload, choiceQuery(choice, new URLSearchParams({ language })), abort)
}

export async function previewOpeningFile(
  upload: OpeningUpload,
  asOf: string,
  abort: AbortSignal,
  choice?: FileChoice,
): Promise<OpeningPreview> {
  return withTimeout(
    async (signal) =>
      readAnswer<OpeningPreview>(
        await apiFetch(`${PATH}?${choiceQuery(choice, new URLSearchParams({ asOf }))}`, {
          method: 'POST',
          headers: { 'Content-Type': upload.type },
          body: upload.bytes,
          signal,
        }),
      ),
    abort,
  )
}

export async function loadOpeningFile(
  upload: OpeningUpload,
  asOf: string,
  employeeId: string | null | undefined,
  idempotencyKey: string,
  choice?: FileChoice,
): Promise<OpeningLoad> {
  const query = choiceQuery(choice, new URLSearchParams({ asOf, ...(employeeId ? { employeeId } : {}) }))
  return withTimeout(
    async (signal) =>
      readAnswer<OpeningLoad>(
        await apiFetch(`${PATH}/apply?${query}`, {
          method: 'POST',
          headers: { 'Content-Type': upload.type, 'Idempotency-Key': idempotencyKey },
          body: upload.bytes,
          signal,
        }),
      ),
    undefined,
    LOAD_TIMEOUT_MS,
  )
}
