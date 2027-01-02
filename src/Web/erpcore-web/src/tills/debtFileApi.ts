import { apiFetch } from '../auth/apiFetch'
import { saveBlob, serverFileName } from '../download'
import type { LeftOutRows } from '../import/LeftOut'
import { choiceQuery, lookAtFile, type FileChoice, type ImportLook } from '../import/match'
import { LOAD_TIMEOUT_MS, withTimeout } from '../inventory/api'
import { readAnswer, type OpeningUpload } from '../inventory/openingFileApi'
import { readProblem } from '../metadata/api'

/* Old debts from a file (ERPCO-958): the template, the check that writes nothing, and the load; for customers and for suppliers. */

export type DebtSide = 'customer' | 'supplier'

export type DebtRowError = {
  /** The column's name (`customer`, `supplier`, `taxId`, `amount`, `number`, `documentDate`, `dueDate`), where the fault is one cell's. */
  field?: string | null
  /** The column's place in the file, counted from 1. */
  column?: number | null
  code: string
  message: string
  /** The other rows of the file the fault is about. */
  rows?: number[] | null
  /** The start of what the cell holds. */
  typed?: string | null
  /** The one name that is close to a name nobody has: a hint, never a choice. */
  nearest?: string | null
  /** What may have been meant: the tax IDs a number cell may stand for, or the amounts to write instead of "1.250". */
  meant?: string[] | null
  /** Who has the row's name, when nobody has its tax ID. */
  sameName?: { name: string; taxId?: string | null }[] | null
  /** The headers of columns that may hold what the row lacks and are not loaded. */
  notLoaded?: string[] | null
  /** The sum written already, for a user who may see it. */
  standing?: string | null
}

export type DebtRow = {
  row: number
  outcome: 'new' | 'empty' | 'invalid'
  /** The name as the file writes it. */
  name?: string | null
  customerName?: string | null
  supplierName?: string | null
  amount: string
  errors: DebtRowError[]
  /** A customer's row only. */
  number?: string | null
  documentDate?: string | null
  dueDate?: string | null
  /** The file gave neither number nor date: the row is the customer's one total. */
  filled?: boolean
}

export type DebtCounts = {
  rows: number
  toSave: number
  empty: number
  invalid: number
  filled: number
  /** How many customers or suppliers the debts are of. */
  parties: number
  amount: string
}

export type DebtPreview = LeftOutRows & {
  entryDate: string
  currency: string
  /** The number and the date a customer's total gets. */
  totalNumber?: string
  totalDate?: string
  /** The file names documents of suppliers, and they are not saved. */
  documentsNotKept?: boolean
  /** What each supplier gets: its rows added up. */
  suppliers?: { supplierId: string; supplierName: string; rows: number; amount: string }[]
  counts: DebtCounts
  rows: DebtRow[]
}

export type DebtLoad = { entryDate: string; currency: string; counts: DebtCounts }

const PATHS: Record<DebtSide, string> = {
  customer: '/api/payments/opening-debts/import',
  supplier: '/api/payments/supplier-opening-debts/import',
}

export async function downloadDebtTemplate(side: DebtSide, language: string): Promise<void> {
  const response = await apiFetch(`${PATHS[side]}/template?language=${encodeURIComponent(language)}`)
  if (!response.ok) throw await readProblem(response)
  saveBlob(await response.blob(), serverFileName(response.headers.get('Content-Disposition')) ?? 'old-debts.xlsx')
}

/** What the columns of the file would be. It saves nothing. */
export function lookDebtFile(
  side: DebtSide,
  upload: OpeningUpload,
  language: string,
  choice?: FileChoice,
  abort?: AbortSignal,
): Promise<ImportLook> {
  return lookAtFile(`${PATHS[side]}/columns`, upload, choiceQuery(choice, new URLSearchParams({ language })), abort)
}

export async function previewDebtFile(
  side: DebtSide,
  upload: OpeningUpload,
  abort: AbortSignal,
  choice?: FileChoice,
): Promise<DebtPreview> {
  return withTimeout(
    async (signal) =>
      readAnswer<DebtPreview>(
        await apiFetch(`${PATHS[side]}?${choiceQuery(choice)}`, {
          method: 'POST',
          headers: { 'Content-Type': upload.type },
          body: upload.bytes,
          signal,
        }),
      ),
    abort,
  )
}

export async function loadDebtFile(
  side: DebtSide,
  upload: OpeningUpload,
  idempotencyKey: string,
  choice?: FileChoice,
): Promise<DebtLoad> {
  return withTimeout(
    async (signal) =>
      readAnswer<DebtLoad>(
        await apiFetch(`${PATHS[side]}/apply?${choiceQuery(choice)}`, {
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
