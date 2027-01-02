import { apiFetch } from '../auth/apiFetch'
import type { ArticleHolder } from '../catalog/articles'
import { saveBlob, serverFileName } from '../download'
import { ProblemError, readProblem } from '../metadata/api'
import type { FieldRule } from '../metadata/types'
import type { LeftOutRows } from './LeftOut'
import { choiceQuery, lookAtFile, type FileChoice, type ImportLook } from './match'

/* Products and customers from a file: the template, the check that writes nothing, and the load. */

export type ImportEntity = 'product' | 'customer' | 'supplier'

export type ImportRowError = {
  /** The field's name in the definition, where the fault is one field's. */
  field?: string | null
  /** The column's place in the file, counted from 1. */
  column?: number | null
  code: string
  message: string
  rules?: FieldRule[] | null
  /** The rows that repeat one another. */
  rows?: number[] | null
  /** The first products that already carry the row's article, and how many do. */
  products?: ArticleHolder[] | null
  total?: number | null
  /** The article typed in the row, where the problem is about it. */
  article?: string | null
  /** What a cell holds that is none of its field's choices, and the values that are. */
  typed?: string | null
  allowed?: string[] | null
  /** What to write instead of an amount that can be read two ways, or the names one tax ID has in the file; `typed` holds what was written. */
  meant?: string[] | null
  /** How many digits a tax ID must have; `typed` holds the ones that were written. */
  needs?: number
  /** The card that has the row's name and phone, of the other role or of the file's own; `writtenOtherwise`: the file writes that phone in another form. */
  card?: { name: string; phone?: string | null; writtenOtherwise?: boolean }
}

/** A check says `new`, `existing` or `invalid`; a load says `created`, `skipped` or `failed`. */
/** `role`: the company has the party as the other of customer and supplier, and a load makes it both. */
export type ImportOutcome = 'invalid' | 'new' | 'role' | 'existing' | 'failed' | 'created' | 'roleAdded' | 'skipped'

export type ImportRow = {
  /** The row's number in the file; the header is row 1. */
  number: number
  outcome: ImportOutcome
  name?: string | null
  /** A product's code, a customer's or a supplier's tax ID. */
  key?: string | null
  existing?: { id: string; isActive: boolean; markedForDeletion: boolean } | null
  /** The name on the card that gets a role; the file may write another. */
  existingName?: string
  /** The kind the row's new card gets, written in the file or not. */
  kind?: string
  /** How many further rows of the file are the same party; they are not listed. */
  repeats?: number
  errors: ImportRowError[]
  /** What to look at in a row that is loaded all the same. */
  warnings?: ImportRowError[] | null
}

export type ImportReport = {
  counts: Partial<Record<ImportOutcome, number>>
  rows: ImportRow[]
  /** The product groups the company does not have, as paths: a check names them, a load has made them. */
  newGroups?: string[]
} & LeftOutRows

/** One wrong column name of a file; `column` is null when the column is not there at all. */
export type HeaderProblem = { column?: number | null; header?: string | null; field?: string | null; problem: string }

type RefusalBody = {
  columns?: unknown
  limit?: unknown
  max?: unknown
  counts?: unknown
  rows?: unknown
}

/** A refused file, with what its problem body says about the file: `ProblemError` carries nothing else of a body. */
export class ImportRefusal extends ProblemError {
  readonly columns: HeaderProblem[]
  /** Which of the file's bounds was passed, and the bound. */
  readonly bound: { name: string; max: number } | null
  /** The rows of a load that was refused for a bad row; nothing of it was written. */
  readonly report: ImportReport | null

  constructor(problem: ProblemError, body: RefusalBody | null) {
    super(problem.status, problem.message, problem.code, problem.errors, undefined, {}, undefined, problem.traceId)
    this.columns = Array.isArray(body?.columns) ? (body.columns as HeaderProblem[]) : []
    this.bound = typeof body?.limit === 'string' && typeof body.max === 'number' ? { name: body.limit, max: body.max } : null
    this.report =
      Array.isArray(body?.rows) && typeof body.counts === 'object' && body.counts !== null
        ? { counts: body.counts as ImportReport['counts'], rows: body.rows as ImportRow[] }
        : null
  }
}

/** A chosen file as it is sent: its bytes are read once, so the load sends what was checked. */
export type ImportUpload = { bytes: ArrayBuffer; type: string }

const path = (entity: ImportEntity) => `/api/metadata/records/${entity}/import`

export async function downloadImportTemplate(entity: ImportEntity, language: string): Promise<void> {
  const response = await apiFetch(`${path(entity)}/template?language=${encodeURIComponent(language)}`)
  if (!response.ok) throw await readProblem(response)
  saveBlob(await response.blob(), serverFileName(response.headers.get('Content-Disposition')) ?? `${entity}.xlsx`)
}

/**
 * Checks a file, or loads it when `apply` is set. Neither has a client time limit: a load of 2,000 rows creates them one by one,
 * and giving up on it would not stop it.
 */
export async function sendImportFile(
  entity: ImportEntity,
  upload: ImportUpload,
  apply: boolean,
  signal?: AbortSignal,
  choice?: FileChoice,
  /** The file has a row per document, so rows of one party are one card. */
  repeats = false,
): Promise<ImportReport> {
  const asked = new URLSearchParams({ ...(apply && { apply: 'true' }), ...(repeats && { repeats: 'true' }) })
  const query = choiceQuery(choice, asked).toString()
  const response = await apiFetch(`${path(entity)}${query && `?${query}`}`, {
    method: 'POST',
    headers: { 'Content-Type': upload.type },
    body: upload.bytes,
    signal,
  })
  if (response.ok) return (await response.json()) as ImportReport
  const body = (await response.clone().json().catch(() => null)) as RefusalBody | null
  throw new ImportRefusal(await readProblem(response), body)
}

export function lookImportFile(
  entity: ImportEntity,
  upload: ImportUpload,
  language: string,
  choice?: FileChoice,
  signal?: AbortSignal,
): Promise<ImportLook> {
  return lookAtFile(`${path(entity)}/columns`, upload, choiceQuery(choice, new URLSearchParams({ language })), signal)
}
