import { apiFetch } from '../../auth/apiFetch'
import { saveBlob, serverFileName } from '../../download'
import type { HeaderProblem } from '../../import/api'
import type { LeftOutRows } from '../../import/LeftOut'
import { choiceQuery, lookAtFile, type FileChoice, type ImportLook } from '../../import/match'
import { ProblemError, readProblem } from '../../metadata/api'

/* Today's prices as a file, and a file of new prices as one draft price document (ERPCO-642). */

export const PRICE_FILE = '/api/catalog/price-setting/file'
const IMPORT = '/api/catalog/price-setting/import'

export type PriceFileRowError = {
  /** The column's place in the file, counted from 1; none where the fault is the whole row's. */
  column?: number | null
  /** What the file's own header of that column says; left out for a column without one. */
  header?: string | null
  code: string
  message: string
  /** The rows that repeat one another. */
  rows?: number[] | null
  /** The start of what the cell holds; left out where there is nothing, or the reader may not see it. */
  typed?: string | null
  /** The company's codes that an unknown one may be: a spreadsheet drops the zeros a code starts with. */
  meant?: string[] | null
}

/** A bad row: its number in the file, the product it is about and everything wrong with it. */
export type PriceFileRow = { row: number; productCode?: string | null; productName?: string | null; errors: PriceFileRowError[] }

/** A file over one document, and what of it one file may hold; `rowsPerFile` is left out where fewer rows would not help. */
export type PriceFileSize = {
  rows: number
  lists: number
  prices: number
  maxPrices: number
  maxLists: number
  rowsPerFile?: number
  listsPerFile: number
}

type RefusalBody = { columns?: unknown; limit?: unknown; max?: unknown; counts?: unknown; rows?: unknown; size?: unknown }

/** A refused file, with what its problem body says about the file: `ProblemError` carries nothing else of a body. */
export class PriceFileRefusal extends ProblemError {
  readonly columns: HeaderProblem[]
  /** Which of the file's bounds was passed, and the bound. */
  readonly bound: { name: string; max: number } | null
  /** The bad rows the server names, the first 100 of `invalid`. */
  readonly rows: PriceFileRow[]
  readonly invalid: number
  readonly size: PriceFileSize | null

  constructor(problem: ProblemError, body: RefusalBody | null) {
    super(problem.status, problem.message, problem.code, problem.errors, undefined, {}, undefined, problem.traceId)
    this.columns = Array.isArray(body?.columns) ? (body.columns as HeaderProblem[]) : []
    this.bound = typeof body?.limit === 'string' && typeof body.max === 'number' ? { name: body.limit, max: body.max } : null
    this.rows = Array.isArray(body?.rows) ? (body.rows as PriceFileRow[]) : []
    const counted = (body?.counts as { invalid?: unknown } | undefined)?.invalid
    this.invalid = typeof counted === 'number' ? counted : this.rows.length
    this.size = body?.size ? (body.size as PriceFileSize) : null
  }
}

/** The draft a load made, and the rows of the file it did not read. */
export type PriceFileDraft = { id: string } & LeftOutRows

/**
 * Makes one draft from the file and answers its id. There is no client time limit: giving up on a load would not stop it, and
 * loading again would make a second draft.
 */
export async function loadPriceFile(upload: { bytes: ArrayBuffer; type: string }, choice?: FileChoice): Promise<PriceFileDraft> {
  const query = choiceQuery(choice).toString()
  const response = await apiFetch(`${IMPORT}${query && `?${query}`}`, {
    method: 'POST',
    headers: { 'Content-Type': upload.type },
    body: upload.bytes,
  })
  if (response.ok) return (await response.json()) as PriceFileDraft
  const body = (await response.clone().json().catch(() => null)) as RefusalBody | null
  throw new PriceFileRefusal(await readProblem(response), body)
}

export function lookPriceFile(upload: { bytes: ArrayBuffer; type: string }, language: string, choice?: FileChoice): Promise<ImportLook> {
  return lookAtFile(`${IMPORT}/columns`, upload, choiceQuery(choice, new URLSearchParams({ language })))
}

/** The template of a large catalogue comes in parts, each of which loads back as one document (ERPCO-1118). */
export type PriceFileParts = { products: number; rowsPerFile: number; files: number }

export async function countPriceParts(signal?: AbortSignal): Promise<PriceFileParts> {
  const response = await apiFetch(`${PRICE_FILE}/parts`, { signal })
  if (!response.ok) throw await readProblem(response)
  return (await response.json()) as PriceFileParts
}

/** Today's prices as a workbook: the file to fill in, so the load's template. */
export async function downloadPriceTemplate(part?: number): Promise<void> {
  const response = await apiFetch(`${PRICE_FILE}?format=xlsx${part ? `&part=${part}` : ''}`)
  if (!response.ok) throw await readProblem(response)
  saveBlob(await response.blob(), serverFileName(response.headers.get('Content-Disposition')) ?? 'prices.xlsx')
}
